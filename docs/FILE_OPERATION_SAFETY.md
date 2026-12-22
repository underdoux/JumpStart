# File Operation Safety

This document records the approved safety design (§1–§11) and what is really implemented (**§12**). Where they differ, §12 describes the code. Tests use temporary directories only.

Main differences from the design today:

- Startup recovery records outcomes it can prove from fingerprints and finishes a rollback that is proven complete. It never resumes an interrupted execution; that operation becomes `NeedsAttention`.
- Removing the source after a cross-volume copy is an opt-in setting. It runs only after every step of the item is verified, and there is no separate dashboard action to remove retained sources later.
- Execution and rollback are available only through the administrator API. There is no dashboard screen and no automatic mode yet.
- Cross-volume watched-state behavior has not been checked on a live server.

## 1. Invariants

These hold at all times, regardless of configuration:

1. **No silent overwrite.** No code path calls a file API with `overwrite: true`.
2. **No automatic deletion of source media.** Jump Start only removes its own temporary files and a verified cross-volume destination copy during rollback while the original source is intact. Cross-volume source removal is a separate, user-enabled step (`RemoveSourceAfterVerification`, off by default): the original is deleted only after its copy and the original both pass verification again (§12).
3. **Write-ahead journaling.** The intent of every step is committed to the journal **before** the step runs, and its outcome after.
4. **Confinement.** Every source and destination path is inside its configured root after full canonicalization and symlink resolution. Source and destination share one root, with one exception: an inbox item is confined to the inbox at its source and to one library root at its destination.
5. **Single writer.** The registered executor serializes operations through one semaphore; filesystem paths are also rechecked immediately before each step to detect outside changes.
6. **Verification before success.** An operation is `Completed` only after its destination is checked on disk and Jellyfin has found the destination item. If Jellyfin has not found it, the verified filesystem result remains `SyncPending` and is retried at server startup.

## 2. Operation model

An **operation** is one video plus its associated sidecars, moved and renamed as a unit. It consists of ordered **steps**:

```
CreateDirectory(dest folder)             – only if missing
MoveFile(video)                          – same-volume rename, or cross-volume copy protocol
MoveFile(sidecar 1..n)
RemoveEmptyDirectory(source folder)      – only if it is empty AND was created for media
                                           (never removes a root or a folder with other files)
```

### State machine

```
Planned ─► Approved ─► Executing ─► Verifying ─► Synchronizing ─► Completed
                          │             │              │
                          ▼             ▼              ▼
                    RollingBack ◄── Failed      SyncPending (files fine; Jellyfin retry)
                          │
              ┌───────────┴────────────┐
              ▼                        ▼
         RolledBack              NeedsAttention (cannot auto-resolve; user decides)

Completed ─► RollingBack ─► RolledBack           (user-requested rollback)
```

Each step has its own state: `Pending → Started → Done | Failed | Reverted`.

## 3. Dry run

Generating a plan never touches the filesystem beyond reads. A plan lists, per item:

```
ORIGINAL PATH:  /downloads/movie_final.mkv
DESTINATION:    /media/movies/Movie Name (2024)/Movie Name (2024).mkv
CONFIDENCE:     97 (Exact) — TMDB 12345 via [tmdbid] tag
OPERATIONS:     Create Directory · Move (same volume) · Rename 2 subtitles
COLLISIONS:     none
STATUS:         Ready for execution
```

Dry run is on by default. Every move, not only the first one for a root, needs a reviewed preview: the executor runs only an item of a stored plan, the plan is that preview, and the request must carry `approved=true`. The dashboard moves only items the person has selected in the displayed plan and confirmed in a dialog that names them and lists the items needing review. Turning dry run off is therefore not gated separately; with dry run off, nothing moves until a preview has been made and approved for that root. (An earlier version of this section asked for a reviewed preview before dry run could be turned off. The per-move rule above is stricter and is what the code enforces.)

## 4. Path validation (`PathValidator`)

For every path, before planning **and again** immediately before execution (the filesystem may have changed):

1. `Path.GetFullPath`, then reject if the result differs in a way that indicates traversal.
2. Walk from the root to the deepest **existing** ancestor; for each, if it is a link, resolve with `ResolveLinkTarget(returnFinalTarget: true)`. Reject if any resolved ancestor lies outside the root.
3. Prefix comparison against the root **with a trailing separator** (so `/media/movies2` is not inside `/media/movies`). Case-insensitive on Windows, case-sensitive elsewhere.
4. Reject the root itself as a move source or destination.
5. Source files that are symlinks are skipped (reported) unless "follow symlinked files" is enabled.
6. Check that the process can write to the nearest existing destination folder (create-and-delete probe in a Jump Start-named temporary file) before the operation is journaled. For a cross-volume copy, check available destination bytes against the source size plus a 1% or 100 MB margin (whichever is larger) before creating its staging file; the check can still race with other writers, so copy and verification failures remain journaled and rolled back where safe.

## 5. Collision detection

A collision exists if the destination path, or any sidecar destination, already exists, **or** if two items in the same plan target the same path. Matching is case-insensitive when the destination volume is case-insensitive (detected by probe).

| Collision type              | Detection                            | Resolution offered                                                                               |
| --------------------------- | ------------------------------------ | ------------------------------------------------------------------------------------------------ |
| Same file already there     | Size equal and SHA-256 of both equal | Mark source as _duplicate of organized file_; nothing moved; user may remove the source manually |
| Same media, different file  | Both resolve to the same external ID | Treat as **version**: suggest a version suffix (`- 2160p`); requires approval                    |
| Different media, same name  | Different IDs / unknown              | Block. Options: rename with suffix ` (2)`, skip, or manual destination                           |
| Two plan items, same target | Plan-level check                     | Second item blocked until resolved                                                               |

Automatic mode **never** resolves a collision on its own; the item goes to _Requires review_.

## 6. Execution protocol

### Same volume (same device ID)

```
1. journal: step Started (intent: src → dst)
2. File.Move(src, dst, overwrite: false)
      – IOException because dst exists ⇒ step Failed (collision raced in) ⇒ rollback
3. verify: dst exists, size == recorded size, src no longer exists
4. journal: step Done
```

A rename within one filesystem is a single metadata change. Jump Start still does not describe the **whole operation** (video + sidecars + folder) as atomic; atomicity is provided by journaling and rollback, not by the OS.

### Cross volume (different device IDs or move fails with a cross-device error)

```
1. journal: step Started (intent: copy src → tmp → dst)
2. open tmp = dst + ".jumpstart-tmp-<opId>" with FileMode.CreateNew
3. stream copy src → tmp while computing SHA-256 of the source bytes read
4. flush tmp to disk (FileStream.Flush(flushToDisk: true))
5. re-read tmp, compute SHA-256; compare with source hash and size
      mismatch ⇒ delete tmp (our own file), step Failed, source untouched
6. preserve timestamps (mtime) on tmp
7. File.Move(tmp, dst, overwrite: false)   ← same volume, final name appears at once
8. verify dst; journal: step Done, record hash
9. source handling per policy:
      KeepSource (default) ⇒ source left in place; operation marked "source retained";
                             dashboard offers "Remove retained sources" (confirmation required)
      RemoveSourceAfterVerify (opt-in) ⇒ journal intent, delete source, journal done
                             (implemented after all steps are verified; see §12)
```

Same-volume vs. cross-volume is determined by comparing device IDs of the source file and the destination folder (Unix `stat` via a small P/Invoke wrapper; volume root comparison on Windows), with the cross-device `IOException` as a fallback signal.

### Ordering

The video moves first, then sidecars. If any sidecar step fails, the operation stops and completed steps are reverted in reverse order (§8). The goal is that a video never ends up in the new location while its subtitles stay behind unnoticed.

## 7. Operation journal

Persisted in SQLite (`operations`, `operation_steps`), WAL mode, `synchronous=FULL`.

| Field                                      | Purpose                                                                          |
| ------------------------------------------ | -------------------------------------------------------------------------------- |
| `operation_id`                             | GUID                                                                             |
| `plan_id`, `plan_item_id`                  | Link back to the approved plan                                                   |
| `jellyfin_item_id`                         | If known                                                                         |
| `operation_type`                           | `RenameMove`, `Rollback`, `RemoveRetainedSource`                                 |
| `original_path`, `destination_path`        | Full paths                                                                       |
| `original_filename`, `new_filename`        | For history display                                                              |
| `sidecars`                                 | JSON list of `{from, to, kind}`                                                  |
| `fingerprint`                              | Size, mtime, SHA-256 of first and last 4 MiB (full hash for cross-volume copies) |
| `state`, `step_states`                     | State machine position                                                           |
| `mode`                                     | `Manual` / `Automatic`                                                           |
| `created_at`, `updated_at`, `completed_at` | UTC timestamps                                                                   |
| `error_code`, `error_message`              | Last error (no secrets, no stack traces in UI)                                   |

## 8. Rollback

Available for `Completed` and `Failed` operations. Before rolling back, **all** of these must hold, otherwise the rollback is refused with a specific reason:

1. Every destination file still exists and matches the recorded fingerprint (size + mtime + partial hash).
2. Every original path is free (nothing has been created there since).
3. Original parent folders exist or can be created inside the root.
4. No newer operation in the journal touches the same files.
5. Paths pass validation again.

Rollback is itself a journaled operation (type `Rollback`) using the same protocol in reverse, so a crash during rollback is recoverable. Rollback never overwrites. If a destination file was modified after the move (fingerprint mismatch), the operation is marked `NeedsAttention` and the user decides.

After a rollback, Jump Start triggers the same targeted Jellyfin refresh for both folders.

## 9. Recovery after a crash or restart

`RecoveryService` runs once at plugin start, before any queue accepts work. For each operation not in a terminal state:

| Journal says                   | Filesystem shows                           | Action                                                                                                                     |
| ------------------------------ | ------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------- |
| Step Started, same-volume move | src exists, dst missing                    | Step never happened → mark Pending; resume if the operation was approved and automatic resume is on, else `NeedsAttention` |
| Step Started, same-volume move | src missing, dst exists with matching size | Step completed before the crash → mark Done, continue                                                                      |
| Step Started, cross-volume     | tmp exists, src intact                     | Delete our tmp, mark Pending                                                                                               |
| Step Started, cross-volume     | dst exists, src intact                     | Re-verify hash; if equal mark Done, else `NeedsAttention`                                                                  |
| Anything                       | both src and dst missing                   | `NeedsAttention` (file moved or deleted externally); nothing touched                                                       |
| Anything                       | both src and dst exist and are not our tmp | `NeedsAttention`                                                                                                           |
| `Synchronizing`                | —                                          | Re-run Jellyfin sync                                                                                                       |

Recovery never deletes anything except Jump Start's own `.jumpstart-tmp-*` files whose source is verified intact, and, once an interrupted rollback is proven complete, the empty folders the operation journaled as created by Jump Start.

## 10. Error handling

| Error                                                             | Behavior                                                                                                                                            |
| ----------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------- |
| `UnauthorizedAccessException` / `EACCES`                          | Step Failed; no retry; message names the folder and the Jellyfin process user                                                                       |
| Insufficient free space / disk full (`ENOSPC`, `ERROR_DISK_FULL`) | Check available bytes before cross-volume staging; if capacity changes during the copy, remove our partial temp file; fail and roll back where safe |
| Network share timeout / `EIO`                                     | Retry up to 3 times with backoff, then Failed + rollback                                                                                            |
| Path too long                                                     | Planning error (never reaches execution)                                                                                                            |
| File locked / in use                                              | Retry later via queue; after limit → Requires review                                                                                                |
| Destination appeared during execution                             | Collision → rollback of completed steps                                                                                                             |

Before cross-volume staging, the executor checks available destination space for the file size plus a margin of 1% or 100 MB, whichever is larger.

## 11. Test obligations

The test suite must include, at minimum, using only temporary directories:

- same-volume and cross-volume moves (cross-volume simulated with a gateway that forces the copy path, plus a real tmpfs-to-disk test on Linux CI);
- collision of every type in §5;
- crash injection after every step of both protocols, followed by recovery;
- hash mismatch during copy;
- permission denied on source folder, destination folder and file;
- symlink escape attempts and `..` in token values;
- rollback refusals for each precondition in §8;
- sidecar failure mid-operation leading to a consistent rollback.

## 12. Current implementation boundary

- Automatic mode never executes (ADR-015). `InboxReviewService` only prepares an inbox plan; every move goes through the Organize tab with `approved=true`.
- A generated plan is kept (`PlanRegistry`, the newest 16, in memory and in SQLite since migration 7) so that an approval can name it; the API and the executor share one registry, and a plan survives a restart. Once an item's files are moved and verified, the item is taken out of its plan; an item that did not move stays. A stored plan is only a proposal: every path is validated again, and each step's expected size and modification time are checked, before anything moves.
- Manual execution requires a caller-supplied approval flag, enabled manual organization, dry-run off, a plan item contained in the plan, and the same currently configured root.
- Preview before a run: every executed item comes from a stored plan (the preview) and an explicit approval, so no move happens without a reviewed preview (§3). There is no separate gate on turning dry run off.
- **Inbox moves use two roots** (`OperationRoots`). Every step's source must lie in the inbox and every destination, created folder and staging file in the library root. The executor refuses an inbox item that names no library root, an item from a library root that would change root, a library root that is not configured, and an inbox and library root that overlap. The journal stores the second root in `operations.destination_root_path` (NULL: same as `root_path`). Rollback moves the file back into the inbox. Rollback is refused, and an interrupted operation becomes `NeedsAttention`, when either root is no longer configured.
- The executor rechecks canonical confinement, link escapes, source size and modification time from preview, source type, duplicate paths, and destination occupancy before journaling and again at each step. It fingerprints moved files with full SHA-256 for verification and rollback.
- Same-volume movement uses `File.Move` without overwrite. Cross-volume movement stages only inside the destination root, flushes and verifies the temp file, publishes without overwrite, and retains the source.
- On process restart, started moves are reconciled only when the source and destination state exactly matches the journaled size, modification time, and SHA-256. Proven no-op steps become `Failed`; proven same-volume moves become `Done`; a verified source-plus-destination pair becomes `Done` with `source_retained=true`. A started folder step becomes `Done` (with `directory_created`) when the folder exists and the journal recorded the intent to create it, otherwise `Failed`. The only filesystem change recovery makes during an interrupted execution is removing Jump Start's own unpublished `.jumpstart-tmp-*` staging file, and only when it is a plain file, the destination is still free, and the source still matches its journaled fingerprint (the step becomes `Failed`); a temp copy whose source changed, missing fingerprints and mismatches stay untouched. The operation is always marked `NeedsAttention`.
- The planner emits one `CreateDirectory` step for every missing folder level (outermost first), and the executor journals each folder's creation intent before creating it, so a rollback or recovery knows exactly which folders Jump Start made and removes only those, and only when empty.
- Fault injection covers crashes after operation creation, started and completed step commits, destination-directory creation, staged-copy verification, retained-source verification, file publication and verification, rollback file movement/verification, deletion of a retained copy during rollback, the checks before removing a cross-volume original, removal of a cross-volume original, cross-volume copy-back staging and publication during rollback, removal of created folders during rollback, and rollback/final operation journal commits. Recovery tests assert that ambiguous files remain untouched. This is broad coverage, but does not yet represent every possible instruction-level crash point.
- Before filesystem work, the executor reports each source and destination file path through Jellyfin's `ILibraryMonitor`. After work or rollback it completes the reports with targeted refresh enabled. Jellyfin's implementation waits 45 seconds before dispatching these refreshes, so Jump Start polls `ILibraryManager.FindByPath` for the primary destination for up to 120 seconds and calls `ReattachUserDataAsync` when found; it skips the polling when that path is in no Jellyfin library folder and there is no watch data to carry, as for an undo back into the inbox. The request waits at most 3 seconds for this (`LibrarySyncGrace`): after that a verified move answers `SyncPending` and the polling and restore go on in the background, which records `Completed`, or the startup-retry message, only while the operation is still `SyncPending`. An undo of that move first stops the background restore under the executor's lock, and a new move waits for watch data still on its way to its source file before reading it. An undo answers the same way and leaves an unfinished restore owed. A verified move stays `SyncPending` if Jellyfin does not find the destination; a background hosted service retries pending operations after server startup without blocking Jellyfin's startup path. This integration has unit coverage; live S5/S6 behavior has been exercised on generated Jellyfin test items, including the item without a provider ID, whose watched status the snapshot restored after the move and after its undo (2026-12-18).
- When rollback cannot verify a moved file or the original path is occupied, the operation remains `NeedsAttention`. When an execution fails partway, its automatic rollback is journaled as `RollingBack` before any file moves back, so a crash during that rollback is reconciled the same way as a crash during a manual rollback.
- Manual rollback of a finished operation is available through `POST /JumpStart/Operations/{id}/Rollback?approved=true`. It accepts `Completed`, `SyncPending`, or interrupted `RollingBack` operations in a currently configured root whose steps are all `Done` or `Reverted`; it verifies every destination file against its journaled SHA-256, refuses without overwriting when an original path is occupied, removes folders the operation created if they are empty, and marks the operation `RolledBack` on success or `NeedsAttention` on refusal.
- Rollbacks are crash-safe: the operation is journaled as `RollingBack` and each affected step as `Started` (with its fingerprint kept) before any file moves. For a cross-volume step whose source was retained, rollback deletes the verified destination copy instead of moving it back. Startup recovery reconciles interrupted rollbacks from fingerprints only — a proven restore becomes `Reverted`, a destination and source that both still match are recorded as a retained copy still to remove, and no ambiguous file is changed. When every file step is proven restored, recovery removes the empty folders the operation created and marks it `RolledBack`; otherwise the operation stays `RollingBack` until an approved retry completes it. A retry skips already-restored steps, finishes the remaining ones, and refuses (leaving files untouched) when a step has no verifiable outcome.
- Watched state: before journaling, the executor snapshots every user's Jellyfin watch data for the primary video into `operation_user_data`; if Jellyfin has the item but the read fails, nothing is journaled or moved. After rediscovery the snapshot is merged into the new item without removing newer data; a failed restore keeps the operation `SyncPending` for the background retry. After a crash, recovery records the restore as owed (`operations.user_data_restore_path`): to the destination when the primary video is proven moved, and to the original path when recovery finishes a rollback. A manual rollback whose restore did not finish is owed the same way. The background retry restores owed data once Jellyfin finds the file; it only writes Jellyfin user data and never touches a file. See [WATCHED_STATE_CONTINUITY.md](WATCHED_STATE_CONTINUITY.md).
- Operation history is exposed read-only through `GET /JumpStart/Operations` and `GET /JumpStart/Operations/{id}` (administrator-only); it never exposes credentials, and SHA-256 fingerprints are omitted from list responses. List entries carry `PrimaryDestinationPath` (the first file move's destination) so the dashboard can name each item.
- Planning is exposed through `POST /JumpStart/Organization/{rootKind}/Plan` and never mutates the filesystem. Execution goes through `POST /JumpStart/Organization/Execute?planId=&sourcePath=&approved=true`: the item must belong to a stored plan, `approved=true` is mandatory, and the executor revalidates manual organization, dry run, root confinement, fingerprints, and destination occupancy immediately before and during every step. Plans are kept in memory only (capped at 16, dropped on restart), so a stale plan cannot execute anything harmful — it simply expires.
- When the inbox is on another volume, the original stays in the inbox after the verified copy. A later plan lists it again and reports the occupied destination as a collision; nothing is overwritten.
- `RemoveSourceAfterVerification` (off by default, chosen by the owner on 2026-12-18) removes originals only after **every** step of the item is copied and verified, so a failure part way still rolls back with every original in place. For each retained original, the executor checks the destination again (size and SHA-256) and the original against its journaled size, modification time and SHA-256, refusing a link. It then journals the step as `Started` with `source_retained=true`, deletes the original through `IFileOperationGateway.DeleteVerifiedSource`, and journals `Done` with `source_retained` set from what is on disk. A failed check or delete keeps the original, records it as retained, and completes the operation with a note; it is never rolled back for that. A crash before the intent leaves both copies and a `Done` retained step; a crash after the intent is reconciled from the files (both present: retained; original gone and destination matching: removed). Same-volume moves are unaffected.
- Rollback of a step whose original was removed copies the verified destination back to a `.jumpstart-tmp-*` staging file beside the original (with the same free-space check, flush and verification as a forward copy), publishes it without overwrite, verifies the original, and only then deletes the destination. A staging file left by an interrupted copy-back is deleted only when it is a plain file and the destination still matches its fingerprint. When the original path already holds a file matching the journaled fingerprint (a copy-back that was interrupted after publishing), rollback deletes only the destination.
