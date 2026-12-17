# Watched-state continuity for items without shared provider IDs

**Status:** decided 2026-12-17 — the owner chose **option A (snapshot and restore)**. Implemented; see §6. Not yet verified on a live Jellyfin server.
**Related:** [JELLYFIN_INTEGRATION.md §5](JELLYFIN_INTEGRATION.md#5-library-synchronization-after-rename--move), [FILE_OPERATION_SAFETY.md](FILE_OPERATION_SAFETY.md).

## 1. The problem

Jellyfin has no supported API to change an item's path. After a Rename + Move, Jellyfin removes the old item and adds a new one at the new path. `ILibraryManager.ReattachUserDataAsync` then moves per-user data (watched, play count, resume position, favorite, rating) to the new item **only through user-data keys the two items share**. For movies and episodes those keys are built from provider IDs.

Live spike S5/S6 (2026-12-08, Jellyfin 12.4) confirmed both sides:

- A movie with a TMDb ID kept `Played=true` / `PlayCount=1` after the move.
- A control item **without** a provider ID became unwatched: the old and new items shared no key, so there was nothing to reattach.

Every user of the server is affected, not only the administrator who approved the move. Items most likely to lack provider IDs are exactly the ones the organizer is meant to fix (badly named files Jellyfin could not identify), so this is not a rare edge case.

## 2. Options

|     | Option                                                                                                                                                                                                                                                                                                                                                                         | What the user sees                                                                                                    | Cost and risk                                                                                                                                                                                                                                                      |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | --------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| A   | **Snapshot and restore.** Before the move, read each user's data for the item with `IUserDataManager.GetUserData(User, BaseItem)` and store it in the operation journal. After Jellyfin rediscovers the destination (the existing `FindByPath` poll), write it back with `IUserDataManager.SaveUserData(User, BaseItem, UserItemData, UserDataSaveReason, CancellationToken)`. | Watched status, resume position, favorites and ratings survive the move for every user, with or without provider IDs. | New journal table (migration 3). Writes to Jellyfin user data, which Jump Start does not do today. Must never overwrite data a user created on the new item in the meantime (restore only fields still at their defaults). `SyncPending` retries must restore too. |
| B   | **Warn and require review.** Plan items whose Jellyfin item has no provider ID and any user data are marked `RequiresReview` with the reason "watched status will reset for N users".                                                                                                                                                                                          | The admin sees the consequence before approving. Watched status is still lost if they approve.                        | Small change in the planner; read-only towards Jellyfin.                                                                                                                                                                                                           |
| C   | **Refuse.** Such items are planned as `Skipped` until they are identified (provider ID added).                                                                                                                                                                                                                                                                                 | Nothing is lost, but these files cannot be organized until matched.                                                   | Smallest change; blocks the use case the organizer exists for.                                                                                                                                                                                                     |

All three keep today's behavior for items **with** a shared provider ID (`ReattachUserDataAsync`, verified live).

## 3. Recommendation

**A, with B as the fallback.** Restore user data from a journaled snapshot; when a snapshot cannot be taken (Jellyfin item not found for the source path, or the user-data read fails), mark the plan item `RequiresReview` with the B warning instead of moving silently.

Reasons: A is the only option that keeps the organizer useful for unidentified files without losing anyone's history; the required Jellyfin APIs exist in the 12.0.0 reference assemblies we compile against; and the snapshot lives in the same write-ahead journal, so a crash or a `SyncPending` retry restores it as well.

## 4. Sketch of option A (for implementation after approval)

1. **Snapshot (before journaling the operation):** resolve the source item with `ILibraryManager.FindByPath(source, false)`; for every user from `IUserManager.Users`, read `GetUserData`; keep only users with non-default data (played, play count, position, favorite, rating, last played).
2. **Journal:** migration 3 adds `operation_user_data(operation_id, user_id, played, play_count, position_ticks, is_favorite, rating, last_played_date, restored)`. Written in the same transaction as `BeginAsync`.
3. **Restore:** after `FindByPath(destination)` finds the new item and `ReattachUserDataAsync` has run, for each snapshot row read the new item's data; write only fields that are still default; mark the row `restored`. Reason: `UserDataSaveReason.Import`.
4. **Retry:** `SyncPending` retries also restore unrestored rows. Rollback restores the snapshot to the item rediscovered at the original path.
5. **Tests:** fake `IUserDataManager`/`IUserManager`; live spike repeating S5/S6 with the no-provider-ID control item, expecting `Played=true` after the move.

## 5. Decision

The owner chose A on 2026-12-17. B and C are not implemented.

## 6. As implemented

- **Capture.** Before an approved item is journaled, `IFileLibrarySynchronizer.CaptureUserData` looks up the Jellyfin item for the primary video with `ILibraryManager.FindByPath` and reads `IUserDataManager.GetUserData` for every user from `IUserManager.GetUsers()`. Only users with history (played, play count, resume position, favorite, rating or last-played date) are kept. A file Jellyfin has never indexed has nothing to keep, so the snapshot is empty.
- **Fallback.** If Jellyfin has an item but its data cannot be read, the move stops before anything is journaled or moved, with the message "Jump Start could not read the watched status of this item, so nothing was moved." This replaces the planning-time `RequiresReview` fallback sketched in §3, because the read-only planner has no Jellyfin access and the read must happen immediately before the move anyway.
- **Journal.** Migration 3 adds `operation_user_data(operation_id, user_id, played, play_count, position_ticks, is_favorite, rating, last_played_ticks)`. The snapshot is written right after `BeginAsync` and before the first filesystem step, and is loaded with the operation (`JournaledOperation.UserData`).
- **Restore.** After Jellyfin rediscovers the destination and `ReattachUserDataAsync` has run, each user's captured data is merged into the new item's data and saved with `UserDataSaveReason.Import`. The merge only adds history: played stays played, the higher play count and later last-played date win, and a resume position, favorite or rating is filled in only where the item has none. Nothing a user recorded on the new item is removed, and repeating the merge is harmless. Users deleted since the move are skipped. If any restore fails, the operation stays `SyncPending` and the background retry restores from the journaled snapshot.
- **Rollback.** A manual rollback reads the watch data at the moved file's current path (falling back to the journaled snapshot if that read fails, so a rollback is never blocked), waits for Jellyfin to rediscover the original path, and merges the data back there.
- **Not covered yet.** An execution interrupted by a crash is left `NeedsAttention` by recovery; its snapshot stays in the journal but is not restored automatically. An interrupted rollback that is finished by recovery or an approved retry does not restore watch data either.
- **Tests.** Fake `IUserManager`/`IUserDataManager` via `DispatchProxy`: capture keeps only users with history, empty when Jellyfin has no item, safe error on a failed read; restore merges without removing newer data, writes nothing when the item already has the history, and reports failure for a retry; executor journals and restores, refuses to move when the read fails, `SyncPending` retry restores from the journal, rollback carries the data back. A live check repeating S5/S6 with the no-provider-ID control item is still to do.
