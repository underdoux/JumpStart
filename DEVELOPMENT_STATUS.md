# Development Status

> Read this file and inspect the source tree before continuing work in a new session. A feature counts as implemented only if its code and tests exist; documentation alone does not count. The rules for working in this repository are in [AGENTS.md](AGENTS.md).

**Last updated:** 2026-12-18
**Current phase:** Phase 10 (advanced providers and checks) is built as planned; absolute-number anime ordering waits for an authorized provider (Later list). Phase 11 (GitHub automation) is built; switching on GitHub Pages waits for the first release. Phase 12 (QA and release) is next, and a release needs the owner's go-ahead. Phase 9 (dashboard) is built; only the real-browser walkthrough under Live checks is open. Phases 1–5, 7 and 8 are done; Phase 6 is done except for the live checks listed under Known issues.
**Being merged:** branch `claude/jumpstart-phase6-skpccx`: **Choose match** on the Organize tab (PRD I-4, manual matching from the dashboard).
**Next task:** Phase 12: QA and release preparation (no tag or release without the owner's go-ahead). See [Next actions](#next-actions).
**Latest on `main`:** PR #45 (an undo into the inbox no longer waits for Jellyfin).

## Project identity

| Item | Value |
|---|---|
| Product | Jump Start — Jellyfin Metadata Enricher & Intelligent Media Organizer |
| Namespace / assembly | `JumpStart` / `JumpStart.dll` |
| Plugin GUID | `869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2` (permanent) |
| Version | 0.1.0 (unreleased) |
| Target | Jellyfin 12.x, compiled against 12.0.0, `targetAbi 12.0.0.0`, `net10.0` |
| Repository | https://github.com/underdoux/JumpStart (**public** since 2026-12-07), default branch `main` |
| Branches | `main` (Phases 1–7; protected: pull request plus Linux and Windows CI checks required). PRs are squash-merged |
| Commit author | `underdoux <327508+underdoux@users.noreply.github.com>` only. On 2026-12-07 the history was rewritten (trees unchanged) and the repository recreated, so no personal e-mail address remains in any commit or ref |
| License | GPL-3.0-or-later, copyright Ajie Wibowo |

## Completed

### Phase 1 — Research & architecture
- Jellyfin 12.4.0 assemblies inspected by reflection; official package layout and manifest format inspected; provider terms reviewed.
- `docs/PRD.md`, `ARCHITECTURE.md`, `PROVIDER_ANALYSIS.md`, `FILE_ORGANIZATION.md`, `FILE_OPERATION_SAFETY.md`, `JELLYFIN_INTEGRATION.md`, `DEVELOPMENT_PLAN.md`.

### Phase 2 — Project foundation
| Item | Where | Tested |
|---|---|---|
| Build setup: `global.json`, `JumpStart.slnx`, central package versions, lock files, analyzers (warnings as errors), `.editorconfig`, `build.yaml` | repo root | build + architecture tests |
| `Plugin` (GUID, dashboard page in main menu, config normalization on save) | `src/JumpStart/Plugin.cs` | GUID/version/resource tests |
| `PluginConfiguration` with safe defaults and range clamping | `Configuration/` | ✅ |
| Dashboard page (status, safety settings, write-only credentials) | `Configuration/configPage.html` | served by Jellyfin 12.4 (S1); JavaScript checked in jsdom against a mocked API (2026-12-18), not yet in a real browser |
| DI registration, startup hosted service | `ServiceRegistrator.cs`, `BackgroundJobs/StartupService.cs` | ✅ live server (S3) |
| SQLite database: integrity check, quarantine, backup, migrations | `Storage/JumpStartDatabase.cs` | ✅ 10 tests |
| Credential store (separate from config, 0600, no logging of values) | `Storage/FileSecretStore.cs` | ✅ 15 tests |
| Admin-only API: Health, Secrets | `Api/JumpStartController.cs` | ✅ controller tests + live 401/403/200 checks (S2) |
| Core: `ConfidenceScore`, `ConfidenceLevel`, `SecretKind`, `CrossVolumeSourcePolicy`, `ISecretStore` | `Core/` | ✅ |
| Architecture tests (Core isolation, file-mutation confinement, no overwrite, version/GUID/ABI sync) | `tests/.../Architecture` | ✅ and verified to fail on injected violations |
| CI workflow, Dependabot | `.github/` | ✅ CI green on GitHub (Linux, Windows, latest-Jellyfin job). Since 2026-12-18 every pull request runs CI, so `main`'s required checks report; one that changes only Markdown, `docs/` or `branding/` skips build and test (before, such a PR could not be merged without an admin bypass) |
| Local Jellyfin 12.4 test server | `scripts/dev-server.sh` | ✅ setup/install verified |
| `scripts/check-versions.sh` | `scripts/` | ✅ positive and negative case |
| `docs/DEVELOPMENT.md`, `CHANGELOG.md` | | |

### Phase 3 — Branding
| Item | Where | Checked |
|---|---|---|
| Asset generator (single geometry source; Inter Bold outlines; resvg rendering) | `scripts/branding/build-assets.mjs` | ✅ runs clean |
| Logos: primary, horizontal (+dark, PNG), vertical (+dark), monochrome (+white), icon, 16 px pixel-grid icon, mark (+dark, currentColor), dashboard | `branding/logo/` | ✅ rendered on light and dark backgrounds |
| Icons 16–1024 px PNG, `favicon.ico` (16/32/48) | `branding/icons/` | ✅ 16/32/48 px inspected zoomed; ICO structure validated |
| GitHub social preview 1280×640 | `branding/social/` | ✅ rendered; centred |
| Brand guidelines with measured WCAG contrast ratios | `docs/BRAND_GUIDELINES.md` | |
| README header (`<picture>`, light/dark) | `README.md` | pushed; not yet viewed on GitHub |
| Dashboard page header with inline mark (`currentColor`, `aria-hidden`) | `Configuration/configPage.html` | ✅ served by Jellyfin 12.4; mark checked on Jellyfin dark and light backgrounds |

### Phase 4 — Metadata engine
| Item | Where | Tested |
|---|---|---|
| Domain model: media kinds, sources, rating choices, field keys; `ExternalIds` (validated IDs), `MediaQuery`, `ProviderRecord`, `ProviderRating`, subject keys | `Core/` | ✅ |
| Matching: title normalization, similarity (Dice on words and bigrams), confidence scoring (title, year, kind, ambiguity penalty) | `Matching/` | ✅ |
| Unified Score (Bayesian adjustment, renormalized weights, "insufficient data") and `CommunityRating`/`CriticRating` selection | `Ratings/` | ✅ values checked by hand |
| Field priority policy (defaults from PROVIDER_ANALYSIS §4, per-field overrides), field merger (language, date sanity, de-duplication, provenance hashes) | `Aggregation/` | ✅ |
| `MetadataAggregationEngine`: TMDB identity (ID → find → search), threshold, secondary adapters, ratings, provenance | `Aggregation/` | ✅ |
| `ProviderHttpClient`: cache, health block, token bucket, retries with `Retry-After`, safe error messages, no URL logging | `Providers/Http/` | ✅ |
| Limit on provider requests in flight across all providers (`MaxConcurrentProviderRequests`, default 4, read on every request; a retry's backoff leaves its slot) | `Providers/Http/ConcurrencyGate.cs`, `ProviderHttpClient.cs` | ✅ 4 gate tests and 1 client test; the client test fails without the limit |
| Provider cache lifetimes and refresh (2026-12-18): season and episode details of an ended or canceled series are kept 30 days instead of 3; a refresh started from the dashboard fetches search, details and OMDb responses again and stores the fresh ones; the cached responses of a turned-off provider are deleted at startup and on every settings save | `Providers/Tmdb/TmdbAdapter.cs`, `Providers/Http/ProviderHttpClient.cs`, `Jellyfin/LookupQueryFactory.cs`, `BackgroundJobs/ProviderCachePurgeService.cs`, `Storage/SqliteProviderCache.cs` | ✅ 15 tests; 8 of them fail when the refresh, the 30-day lifetime or the purge is taken out |
| `ArtworkDownloader` (HTTPS allow-list `image.tmdb.org`) | `Providers/Http/` | ✅ |
| TMDB adapter (movies, series, seasons, episodes; v3 key or v4 token) | `Providers/Tmdb/` | ✅ synthetic fixtures; ✅ live 401 handling |
| OMDb adapter (details by IMDb ID; IMDb, Rotten Tomatoes, Metacritic ratings; daily quota and invalid-key handling) | `Providers/Omdb/` | ✅ synthetic fixtures |
| `ProviderHealthMonitor` | `Health/` | ✅ |
| Optional IMDb ratings file (M-4): `ImdbRatingsReader` (header, row and size checks), `ImdbDatasetImporter` (daily, 64 MB download cap, keeps the stored file on any failure), `ImdbDatasetRatingAdapter` (preferred over OMDb's IMDb rating), migration 5 with two table slots, scheduled task "Update IMDb ratings", `GET /JumpStart/ImdbDataset`, `POST /JumpStart/ImdbDataset/Import`, dashboard switch and **Download IMDb ratings now** (built 2026-12-18, ahead of Phase 10, at the owner's request) | `Providers/ImdbDataset/`, `Storage/SqliteImdbRatingStore.cs`, `BackgroundJobs/ImdbDatasetTask.cs`, `Api/ImdbDatasetController.cs` | ✅ 28 tests; ✅ live on Jellyfin 12.4: migration 5 applied, task listed with a daily trigger, 401 without a token, 409 while off, plain failure message when IMDb is unreachable. A real download was not possible from the build environment |
| SQLite migration 1: `provider_cache`, `ratings`, `provenance`, `identifications`; cache with LRU size cap; enrichment store | `Storage/` | ✅; ✅ migration applied on live server |
| Jellyfin providers: Movie, Series, Season, Episode, Image (`Jump Start`) | `Jellyfin/` | ✅ mapping tests; ✅ listed and enabled on live Jellyfin 12.4 |
| "Preserve existing metadata": an automatic refresh keeps every filled field of an item already refreshed once; ratings still update; a refresh started from the dashboard is not held back | `Jellyfin/ExistingMetadataKeeper.cs` | ✅ setting, refresh kind, first refresh, series status, people and provider tests; not tried on a live server |
| Admin API: `GET /JumpStart/Providers`, `POST /JumpStart/Providers/{source}/Test`, `GET /JumpStart/Items/{itemId}/Ratings` | `Api/MetadataController.cs` | ✅ controller tests; ✅ live |
| Settings: provider switches, minimum confidence (80), rating sources, Unified Score weights, cast limit, cache size, field priorities | `Configuration/` | ✅; ✅ live save with normalization |
| Dashboard: Metadata section and Providers section with connection test buttons | `Configuration/configPage.html` | served by Jellyfin 12.4; JavaScript checked in jsdom against a mocked API (2026-12-18), not yet in a real browser |
| Architecture tests: domain layers (Core, Matching, Aggregation, Ratings) free of Jellyfin/IO; secrets read only by `Providers/` and `Storage/` | `tests/.../Architecture` | ✅ verified to fail on injected violations |

Live checks on Jellyfin 12.4 (2026-12-07): migration 1 applied (schema version 1); Jump Start listed among Movie, Series, Season, Episode and image fetchers; `Providers` and `Test` endpoints answer; a deliberately invalid TMDB key in a test library ("JS Test Movies", one generated 1-second video) produced TMDB's real 401, handled as a warning, with the key absent from logs and databases (only in `secrets.json`, mode 0600). The invalid key was removed afterwards.

### Phase 5 — Organizer foundation (planning surface and the identification signals of ARCHITECTURE §5 implemented)

| Item | Where | Tested |
|---|---|---|
| Read-only scan → filename/folder parsing → media classification → metadata enrichment → destination plan | `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ isolated temporary-directory tests |
| Movie folder/file plan and associated sidecar rename | `MediaOrganizer/Planning/` | ✅ |
| Confidence threshold review state; unsafe provider title sanitization; existing destination collision | `MediaOrganizer/Planning/`, `FileOperations/` | ✅ |
| Movie year/title parsing, episode folder parsing, multi-episode endings, specials, and TV-root classification rules | `MediaOrganizer/Parsing/`, `MediaOrganizer/Classification/` | ✅ 7 corpus cases |
| Series-first lookup and episode destination planning with season/episode title | `MediaOrganizer/Planning/` | ✅ |
| Air-date lookup for an episode named by date (2026-12-18): the series candidates are checked for exactly one episode that aired that day, and its season and episode number are used for the lookup and the planned name; Jellyfin's own refresh finds the episode the same way | `Core/Interfaces/IEpisodeDateLookup.cs`, `Providers/Tmdb/TmdbAdapter.cs`, `Aggregation/MetadataAggregationEngine.cs`, `Jellyfin/LookupQueryFactory.cs`, `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ 20 tests; 8 fail when the lookup is weakened |
| Runtime check for an uncertain movie file (2026-12-18): when the search alone stays under the confidence threshold, the file's playing time is read through Jellyfin's media encoder and compared with the three best candidates' TMDB runtimes; +10 within 5%, +5 within 15%, −10 beyond 30% | `Matching/MatchScorer.cs`, `Matching/CandidateChecks.cs`, `Aggregation/MetadataAggregationEngine.cs`, `Jellyfin/JellyfinMediaLengthReader.cs`, `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ 10 tests and 3 changed planner tests; 6 fail when the check is weakened |
| Episode check while identifying the series of an episode file (2026-12-18): the three best series candidates are asked for the file's season and episode; +10 when it exists, −25 when it does not | `Matching/MatchScorer.cs`, `Matching/MediaIdentificationEngine.cs`, `Aggregation/MetadataAggregationEngine.cs`, `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ 6 tests and 1 changed planner test; 4 fail when the check is taken out |
| Episode planner preserves S00 special numbering; anime absolute numbering without a verified order stays for review | `MediaOrganizer/Planning/` | ✅ |
| Multiple video qualities target separate filenames; existing versions are not overwritten | `MediaOrganizer/Planning/`, `FileOperations/` | ✅ |
| Jellyfin stack resolver preserves movie part indices in distinct planned names | `MediaOrganizer/Scanner/`, `MediaOrganizer/Planning/`, `MediaOrganizer/NamingTemplates/` | ✅ |
| Sidecar grouping, incomplete-download detection, link skipping, maximum scan depth and access-denied reporting | `MediaOrganizer/Scanner/` | ✅ isolated filesystem tests (permission case on Linux non-root) |
| A sidecar destination occupied by a directory blocks the complete plan | `MediaOrganizer/Planning/` | ✅ |
| Configurable roots, six validated templates, bounded scan size, Dashboard fields | `Configuration/`, `MediaOrganizer/NamingTemplates/` | ✅ configuration and planner tests |
| Plan leaves source files untouched | `MediaOrganizer/Planning/` | ✅ |

The read-only planner and its current corpus are implemented. Same-media collision classification remains conservative: matching or unknown collisions stay in manual review because the planner has not yet verified both files against the same external identity. Absolute-number anime metadata remains pending an authorized ordering provider; unmatched episodes stay in review rather than being treated as season numbering.

### Phase 6 — Safe Rename + Move (code complete; live checks open)

| Item | Where | Tested |
|---|---|---|
| SQLite v2 operation and ordered-step journal; updates require exactly one existing row | `Storage/` | ✅ migration and executor tests |
| Explicit approval, manual-organization enabled, dry-run disabled, configured-root match, plan membership, and stale size/mtime rejection | `FileOperations/SafeFileOperationService.cs` | ✅ temporary-directory tests |
| Canonical root confinement, symbolic-link escape checks, duplicate source/destination checks, and preflight collision rejection | `FileOperations/` | ✅ planner/executor tests |
| Same-volume move without overwrite, SHA-256 verification, and reverse-order rollback | `FileOperations/` | ✅ injected sidecar failure test |
| Cross-volume temp copy, durable flush, hash/size verification, atomic publish, timestamp preservation, source retained | `FileOperations/` | ✅ simulated cross-volume test |
| Opt-in removal of cross-volume originals after every step is verified (re-verify both copies, journaled intent, gateway delete), and copy-back on rollback with staging cleanup | `FileOperations/SafeFileOperationService.cs`, `FileOperations/IFileOperationGateway.cs` | ✅ 8 tests, including crashes before and after removal and during copy-back |
| Destination permission probe before journaling; available destination space check before cross-volume staging; safe failure rolls back created folders | `FileOperations/` | ✅ fake permission/capacity failures and physical probe checks in isolated temp-directory tests |
| Startup audit reconciles interrupted file moves only when size, mtime, and SHA-256 prove the outcome; removes only its own unpublished staging copy when the source is proven intact, leaves ambiguous files untouched, and marks the operation `NeedsAttention` | `BackgroundJobs/OperationRecoveryService.cs`, `FileOperations/` | ✅ simulated crash tests for same-volume move and cross-volume publish |
| Fault injection after journal begin/intent/result commits, directory creation, staged-copy verification, retained-source verification, publish verification, rollback movement/verification/commit, retained-copy deletion during rollback, and created-folder removal during rollback | `FileOperations/`, tests | ✅ temporary-directory recovery tests (crash-matrix review 2026-12-17) |
| Crash-matrix gaps closed (2026-12-17): folder-creation intent journaled before creating, one folder step per missing level, watched-state capture/merge/restore (synchronizer and executor, including refusal on a failed read, `SyncPending` retry and rollback), migration 3, recovery removes Jump Start's own unpublished staging copy when the source is proven intact, a failed execution's rollback is journaled as `RollingBack` and is reconciled after a crash, retained cross-volume copies are deleted (not moved) on rollback, and a proven-complete interrupted rollback is finished by recovery (empty created folders removed, `RolledBack`) | `FileOperations/SafeFileOperationService.cs`, `FileOperations/IFileOperationGateway.cs`, `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ 292 tests |
| Jellyfin monitor notifications on affected file paths, targeted refresh, rediscovery polling, and `ReattachUserDataAsync`; unresolved refreshes persist as `SyncPending` and retry in a background service after startup | `FileOperations/JellyfinFileLibrarySynchronizer.cs`, `BackgroundJobs/LibrarySynchronizationRecoveryService.cs`, `Storage/` | ✅ 272 tests; ✅ live S5/S6 with a shared TMDb ID; watched state is not preserved by Jellyfin when the item has no shared provider ID |
| Watched-state snapshot and restore for items without shared provider IDs (owner chose option A, 2026-12-17): SQLite migration 3 `operation_user_data`; capture via `IUserDataManager` before journaling, refusal to move when Jellyfin has the item but the read fails, merge-only restore after rediscovery, `SyncPending` retry restores from the journal, manual rollback carries the data back | `FileOperations/JellyfinFileLibrarySynchronizer.cs`, `FileOperations/SafeFileOperationService.cs`, `Storage/` | ✅ 302 tests; live repeat of S5/S6 still to do |
| Operation history: journal query, `GET /JumpStart/Operations` (newest first, paged) and `GET /JumpStart/Operations/{id}` (ordered steps), admin-only | `Storage/SqliteOperationJournal.cs`, `Api/JumpStartController.cs` | ✅ controller tests |
| Manual rollback of a `Completed`/`SyncPending` operation via `POST /JumpStart/Operations/{id}/Rollback?approved=true`; every destination is verified against its journaled SHA-256, an occupied original path aborts without overwrite, empty created folders are removed, and the operation becomes `RolledBack` or `NeedsAttention` | `FileOperations/SafeFileOperationService.cs` | ✅ restore, occupied-original refusal, dry-run refusal, changed-root refusal, executing-state refusal, unknown-id tests |
| Watch data after a crash: recovery records a restore as owed to the destination of a proven move or to the original path of a finished rollback (migration 6, `operations.user_data_restore_path`); the background retry restores it once Jellyfin finds the file; a rollback first merges the data read at the moved file into the journal | `FileOperations/SafeFileOperationService.cs`, `BackgroundJobs/OperationRecoveryService.cs`, `Storage/SqliteOperationJournal.cs` | ✅ 7 simulated-crash tests |
| Crash-safe manual rollback: the rollback intent (`RollingBack`) and each step's `Started` state are journaled before any file moves; startup recovery reconciles interrupted rollbacks from fingerprints only (proven outcomes recorded, ambiguous files untouched, operation stays `RollingBack`); an approved retry finishes the restore | `FileOperations/SafeFileOperationService.cs`, `BackgroundJobs/OperationRecoveryService.cs`, `Storage/` | ✅ simulated-crash tests: interrupted rollback, retry finishing the restore, changed-root refusal, sync-retry exclusion |
| Plan + execute API: `POST /JumpStart/Organization/{rootKind}/Plan` (read-only plan via the saved templates/threshold) and `POST /JumpStart/Organization/Execute?planId=&sourcePath=&approved=true` (executes one approved item after the full safety re-check); plans are held in an in-memory registry capped at 16 entries and must be regenerated after a restart | `Api/OrganizationController.cs`, `FileOperations/PlanRegistry.cs`, `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ controller tests: admin policy, unknown plan 404, no-approval 409, plan-then-execute moves the item |

### Phase 7 — Sidecars (complete)

| Item | Where | Tested |
|---|---|---|
| Folder-level artwork (`poster.jpg`, `fanart.jpg`, `folder.jpg`, `backdrop*.jpg`, `banner`, `logo`, `clearart`, `clearlogo`, `landscape`, `thumb`, `disc`) attaches to the single video of its folder; folders with several versions leave it orphaned | `MediaOrganizer/Scanner/MediaScanner.cs` | ✅ scanner tests |
| `<stem>.trickplay/` preview folders are skipped with a dedicated reason instead of being scanned as ordinary folders | `MediaScanner.cs`, `Core/Enums/ScanSkipReason.cs` | ✅ scanner test |
| Sidecar destination rule: stem-prefixed sidecars get the planned stem with the original suffix preserved; folder-level artwork keeps its own name | `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ planner tests |
| Ambiguous sidecars (Subs/, multi-version folders) are planned as steps and therefore move only when the approved `RequiresReview` item executes | `OrganizationPlanner.cs` | covered by existing review-approval tests |
| Video + sidecars + artwork move in one journaled operation and roll back together | `FileOperations/SafeFileOperationService.cs` | ✅ executor test |

Media files move only through the executor. Two API endpoints reach it, execute and rollback; both require `approved=true`, manual organization enabled, dry run off, a currently configured root, and fingerprint verification of every file. Startup recovery reconciles only clearly proven outcomes in the journal. During an interrupted execution its only filesystem change is removing Jump Start's own unpublished staging copy when the source is proven intact; the operation still becomes `NeedsAttention`. An interrupted rollback whose every file step is proven restored is finished by recovery (empty created folders removed, `RolledBack`); anything ambiguous stays `RollingBack` for an approved retry. A successful filesystem move is not rolled back when Jellyfin refresh fails; it remains `SyncPending` for a background retry after startup. Cross-volume source removal runs only when the owner turns it on, after every step is verified and both copies are checked again; rollback copies the file back. Watched state for items without shared provider IDs is now snapshotted and restored ([docs/WATCHED_STATE_CONTINUITY.md](docs/WATCHED_STATE_CONTINUITY.md)). Watch data is also restored after a crash: to the destination of a proven move, and to the original path of a rollback finished by recovery or an approved retry. Still open in Phase 6: a live repeat of S5/S6 with the no-provider-ID control item.

### Phase 8 — Automatic processing (complete with this branch)

| Item | Where | Tested |
|---|---|---|
| Two-root execution: a source is confined to the inbox and its destination to a library root. Refused: an inbox item without a library root, a library item that would change root, an unconfigured destination root, and an inbox that overlaps the library root | `Core/Models/OperationRoots.cs`, `FileOperations/SafeFileOperationService.cs` | ✅ `InboxToLibraryExecutionTests` |
| Migration 4: `operations.destination_root_path` (NULL means the same root as `root_path`); rollback returns the file to the inbox; rollback and recovery stop when either root is no longer configured | `Storage/` | ✅ executor tests |
| Inbox planning: episodes go to the TV root, everything else to the Movies root. A missing or overlapping root blocks the item before any provider request | `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ planner tests |
| Parser fix: `S01E02` and `1x05` parse in the inbox, and the year in `The.Matrix.1999` is no longer read as an episode | `MediaOrganizer/Parsing/MediaNameParser.cs` | ✅ parser tests |
| `destinationRootKind` in plan responses and `destinationRootPath` in operation details | `Api/` | ✅ operation detail; no test asserts the plan field |
| File stability monitor: unchanged size and time over the configured checks and interval, settle delay, minimum size, partial-download markers (shared with the scanner), open test (sharing nothing on Windows). Registered but not yet called by anything | `MediaOrganizer/Automation/FileStabilityMonitor.cs` | ✅ `FileStabilityMonitorTests`, `IncompleteDownloadMarkersTests` |
| Inbox watcher and queue: runs only while `EnableAutomaticOrganization` is on and an inbox is set. `FileSystemWatcher` plus a full scan every 10 minutes and after lost events; a bounded channel (1,000) that drops a path already queued and queues a path offered during its own check again once that check ends (since 2026-12-18; before, such a recheck could be lost until the next full scan); one worker re-checks each file with the stability monitor at the time it names. A stable file is only logged, never planned or moved | `MediaOrganizer/Automation/InboxWatcherService.cs`, `InboxPipeline.cs`, `InboxWorkChannel.cs` | ✅ `InboxPipelineTests`, `InboxWatcherServiceTests` (real folder); live on Jellyfin 12.4: a file with a `.part` sibling was held back and reported once the marker went |
| Approval gate (owner decision: automatic mode only plans). `InboxReviewService` collects finished downloads, prepares one inbox plan once the inbox has been quiet for 30 s, keeps it for the Organize tab, skips a file that is unchanged since its last plan, and retries a failed plan after 10 minutes. `GET Organization/Inbox/Review` and `GET Organization/Plans/{id}`; the Organize tab shows the prepared plan | `MediaOrganizer/Automation/InboxReviewService.cs`, `Api/OrganizationController.cs`, `configPage.html` | ✅ 8 unit tests; ✅ live on Jellyfin 12.4: three inbox files were planned about a minute after they were found, the plan opened with 200, the files were unchanged (SHA-256) |
| Scheduled task "Plan the inbox" (plan only, no default schedule). It prepares an inbox plan on demand or on a schedule the administrator adds, and shows a failed plan as a failed run | `BackgroundJobs/InboxPlanTask.cs`, `InboxReviewService.PrepareNowAsync` | ✅ 2 unit tests; ✅ live on Jellyfin 12.4: listed under Jump Start with no trigger, a manual run completed, prepared a plan for the three inbox files, and left them unchanged (SHA-256) |
| Soak test (the phase's exit criterion): 24 simulated downloads over 10 hours with stalls of up to 45 minutes, repeated change events and the 10-minute rescan, through the real queue, stability monitor, pipeline and approval service. No download reaches the approval service before it has finished, and each is planned once. Three random seeds. A second test restarts the server after 3 hours, with downloads running and checks queued: the restart forgets the queue and the prepared plan, the startup scan finds every file again, and nothing is handed on early | `tests/.../Automation/InboxSoakTests.cs` | ✅ passes; checked that it fails when a download without a marker or open handle pauses longer than the settle delay, and that the restart test fails without the startup scan |
| `ItemAdded` handling (plan only, off by default: `EnableLibraryItemPlanning`). `LibraryItemAddedListener` passes each file-backed film or episode Jellyfin adds to `LibraryReviewService`, which keeps those inside the Movies, TV or Anime root (never the inbox) and, once no item has arrived for 60 s, prepares one plan per root that covers only the added files. A plan with nothing to do (for example a film Jump Start just moved) does not replace one that still waits. A failed plan is retried after 10 minutes. `GET Organization/Library/Review`; the Organize tab shows each prepared plan with a button to open it | `Jellyfin/LibraryItemAddedListener.cs`, `MediaOrganizer/Automation/LibraryReviewService.cs`, `OrganizationPlanner.PlanConfiguredRootItemsAsync`, `Api/OrganizationController.cs`, `configPage.html` | ✅ 17 unit tests and 1 planner test (paths built with `Path.Combine`, so they also run on Windows); ✅ live on Jellyfin 12.4: a generated film added to a Movies library was planned about a minute later, the plan held only that film, and the file and the inbox were unchanged |

An inbox item, or a film Jellyfin added to a library, moves only when an administrator approves it on the dashboard's Organize tab (or through the API). With automatic organization or library item planning on, Jump Start prepares the plan by itself; it never moves a file on its own.

### Phase 9 — Dashboard (started)

| Item | Where | Tested |
|---|---|---|
| Settings, Organize and History tabs. Organize: plan for a saved root, review table with filter, details, selection, confirmation dialog, one-at-a-time moves with per-row results, expired-plan handling, dry-run and manual-organization blocks. History: paged list, operation details, undo and finish-undo with confirmation. See [DASHBOARD_ORGANIZER_PLAN.md §6](docs/DASHBOARD_ORGANIZER_PLAN.md#6-as-implemented) | `Configuration/configPage.html` | scripted jsdom test against a mocked API (not in the repository); not yet in a real browser |
| `PrimaryDestinationPath` in history entries, so each row names its item | `Storage/SqliteOperationJournal.cs`, `Api/` | ✅ `InboxToLibraryExecutionTests` |
| Queue: the Organize tab lists files still arriving in the inbox (with the next size check) and finished downloads waiting to be planned, refreshed every 30 s while the tab is open. `GET Organization/Inbox/Review` returns `ArrivingFiles`, `Arriving` and `Waiting` (at most 100 each) | `MediaOrganizer/Automation/InboxPipeline.cs`, `InboxReviewService.cs`, `Api/OrganizationController.cs`, `configPage.html` | ✅ `InboxPipelineTests`, `InboxReviewServiceTests`; scripted jsdom test of the list |
| Ratings tab (PRD M-11): search the libraries by name (movies, series, seasons, episodes; at least two letters, first 20 by name), then see the stored ratings with votes and provider, the Unified Score, and which provider each field came from. `GET Items?search=` uses the existing `GET Items/{id}/Ratings`. It only reads | `Api/MetadataController.cs`, `configPage.html` | ✅ `MetadataControllerTests`; scripted jsdom test of the tab |
| Maintenance tab: database state, schema version and size on disk; cached provider answers per provider against the size limit; **Clear cached provider data** with a confirmation dialog. `GET Maintenance` and `POST Maintenance/ProviderCache/Clear?approved=true` (409 without approval, 503 when the database is unavailable). Clearing touches only `provider_cache`, never identifications, ratings, the journal or media | `Api/MaintenanceController.cs`, `Storage/SqliteProviderCache.cs`, `Storage/JumpStartPaths.cs`, `configPage.html` | ✅ `MaintenanceControllerTests`, `SqliteStoresTests`; scripted jsdom test of the tab |
| Manual matching (PRD I-4): **Choose match** in a movie's or episode's details on the Organize tab searches TMDB (movies, or series for an episode) with the file name's title and year or a typed title and year, lists up to 10 matches with fit, year, summary and a TMDB link, and also takes a TMDB ID. `GET Organization/Plans/{id}/Candidates` reads only; `POST Organization/Plans/{id}/Match` looks the ID up on TMDB (an unknown ID is refused, so there is no silent title search), plans that one item again with the ID as a verified match while the plan's other destinations stay reserved, marks a new duplicate on both items, and stores the plan under the same ID. No file moves; the item still needs approval. Unknown files and extras are refused, as are a changed organizer folder and a file that is gone | `MediaOrganizer/Planning/OrganizationPlanner.cs`, `Api/OrganizationController.cs`, `Api/MatchCandidateResponse.cs`, `Configuration/configPage.html` | ✅ 12 planner tests (`ManualMatchTests`) and 5 controller tests on generated files; the panel checked in jsdom (search from the file name and typed, TMDB link, script-looking titles shown as text, bad ID, refusal, the row turning Ready, no move). ✅ Live on Jellyfin 12.4 (2026-12-18) with test answers in the provider cache: a movie blocked because TMDB could not be reached became Ready with the chosen ID, the plan kept its ID, a bad ID gave 400, and the file stayed where it was |
| Accessibility pass: code review of names, focus and live regions, focus outline, focus after Show more, notice contrast (keyboard-only walkthrough and theme look in a real browser still open) | `Configuration/configPage.html` | 🟡 checked with a scripted DOM test |

### Phase 10 — Advanced (built 2026-12-18)

| Item | Where | Tested |
|---|---|---|
| Trakt ratings (M-6): `TraktAdapter` reads the Trakt community rating with votes and a link to the Trakt page, for movies and series by IMDb ID (or TMDB ID when there is none) and for episodes by IMDb ID. Seasons have none. It needs only a Trakt client ID, sent in the `trakt-api-key` header, never in the URL, cache key or logs. 401/403 is a permanent failure with a plain message; a title nobody rated gives no rating. Setting "Use Trakt" (on, but inactive until a client ID is stored); turning it off deletes Trakt's cached answers | `Providers/Trakt/`, `Configuration/`, `BackgroundJobs/ProviderCachePurgeService.cs` | ✅ 11 adapter tests plus controller, purge and configuration checks, on synthetic fixtures. No live Trakt call: that needs the owner's client ID |
| AniList scores (M-7): `AniListAdapter` (keyless GraphQL) gives the AniList average score (0–100) with the number of scores and a link, for Japanese, Chinese and Korean animated movies and series. AniList shares no ID with TMDB, so the new `ITitleRatingSourceAdapter` hands it TMDB's record (original language added to it); it searches the original name, then the translated one, and uses a score only when exactly one entry of the same kind (movie, or TV/TV short/ONA) started within a year carries that name (the exact year breaks a tie). Episodes and seasons get none. Setting "Use AniList for anime", **off by default** because no key is asked; turning it off deletes its cached answers. `ProviderHttpClient` now sends POST bodies (cache key = path plus the body's SHA-256) and paces AniList to 1 request per 2 s (30 a minute) and Trakt to 3 a second. The AniList score is shown and stored but has no Unified Score weight | `Providers/AniList/`, `Core/Interfaces/ITitleRatingSourceAdapter.cs`, `Aggregation/MetadataAggregationEngine.cs`, `Providers/Http/` | ✅ 15 adapter tests, an engine test, a POST and cache-key test, purge and configuration checks, on synthetic fixtures. No live AniList call was made |
| Fanart.tv artwork (M-8): `FanartTvAdapter`, the first `IArtworkSourceAdapter`, offers posters, backgrounds, logos, banners, thumbnails, clear art and disc images for movies (by TMDB ID, or IMDb ID) and series (by TheTVDB ID, which TMDB supplies); seasons, episodes, season posters and character art get none. `GetArtworkAsync` lists TMDB's images first, then each configured image provider's, with TMDB's IDs; a failing image provider loses no TMDB image, and enrichment never asks an image-only provider for metadata. Fanart.tv's `http://` image addresses are changed to `https://`, only `assets.fanart.tv` is accepted (now on the download allow-list), images are sorted by likes, and `00` means no text. The project key and the optional personal key are added to the address only when the request is sent, so they reach no cache key or log; 401/403 is a permanent failure; answers are cached 3 days. New image kinds Banner, Thumb, ClearArt and Disc map to Jellyfin's Banner, Thumb, Art and Disc, and the image provider now lists them for movies and series. Setting "Use Fanart.tv images" (on, but inactive until a key is stored); turning it off deletes its cached answers | `Providers/FanartTv/`, `Core/Interfaces/IArtworkSourceAdapter.cs`, `Aggregation/MetadataAggregationEngine.cs`, `Jellyfin/JumpStartImageProvider.cs`, `Providers/Http/ArtworkDownloader.cs` | ✅ 13 adapter tests, an engine test, image-type mapping, allow-list, controller, purge and configuration checks, on synthetic fixtures. No live Fanart.tv call: that needs the owner's key |
| TheTVDB v4 (M-5): `TvdbAdapter` adds series and episode titles, overviews, air dates, runtimes, English genres and series status after TMDB; the existing field policy lets TheTVDB's episode title and air date win. It never searches: it uses the TheTVDB ID that TMDB gives for the series and for each episode, so the episode is the one TMDB matched whatever order either site numbers it in. Seasons and movies get nothing. Titles and overviews come only from the translation in the library's language (or the original text when the series is in that language), so a Japanese name never lands in an English library. It signs in with the user's API key and optional subscriber PIN (`POST v4/login`): the credentials go into the body only when the request is sent, the sign-in is never cached, and the bearer token is kept in memory for 24 hours, renewed when the key or PIN changes, and renewed once when TheTVDB answers 401 before the request fails permanently. Answers are cached 24 hours. Setting "Use TheTVDB" (on, but inactive until a key is stored); turning it off deletes its cached answers. Absolute (anime) ordering is not part of this item | `Providers/Tvdb/`, `Configuration/`, `BackgroundJobs/ProviderCachePurgeService.cs` | ✅ 18 adapter test cases and an engine test on real adapters (TheTVDB title and date win, TMDB's overview stays), plus controller, purge and configuration checks, on synthetic fixtures. No live TheTVDB call: that needs the owner's key and PIN |
| Metadata quality score (M-13): `MetadataQualityCalculator` scores a movie, series or episode from 0 to 100 from weighted checks (movies and series: title, overview, poster, a TMDB/IMDb/TVDB ID, date, genres, backdrop, community rating, logo, age rating; episodes: overview, title, air date, thumbnail, ID) and lists what is missing, the most important first; seasons are not scored. `MetadataQualityReader` reads the checks from what Jellyfin keeps on the item, so the report needs one library query and no query per item; people are not checked for that reason. `GET /JumpStart/Metadata/Quality?kind=&limit=` (administrator only, 400 for an unknown kind) returns the totals, the average and the least complete items (50 by default, at most 200). Dashboard: **Metadata quality** on the Ratings tab, read only | `Aggregation/MetadataQualityCalculator.cs`, `Jellyfin/MetadataQualityReader.cs`, `Api/MetadataController.cs`, `Configuration/configPage.html` | ✅ 9 calculator tests and 6 controller tests on generated items; the dashboard panel checked in jsdom (results, all complete, empty library, error). Not run on a real library yet |
| Duplicate candidates (O-12): `OrganizationPlanner` gives each item identified with at least High confidence (80) a duplicate key (TMDB subject, last episode number, resolution, edition, part) and, after the plan is built, marks items that share it; it also reports a video already in the destination folder with the planned name and another extension. Candidates name each other in `DuplicateCandidates`, get a reason and wait for review (never `Ready`, so automatic mode cannot treat them as ready); their steps stay so a person can approve the copy to keep. Nothing is merged or deleted. The plan response and the Organize tab's item details show the list. Duplicates elsewhere in the library, outside the plan and the destination folder, are not searched | `MediaOrganizer/Planning/OrganizationPlanner.cs`, `Core/Models/PlanItem.cs`, `Api/PlanItemResponse.cs`, `Configuration/configPage.html` | ✅ 5 planner tests (same movie twice, different qualities, below High confidence, same episode twice, same name at the destination), a stacked-parts check and a controller test, on generated files; the item details checked in jsdom |
| Artwork management: **Fetch missing images** on the Ratings tab asks Jellyfin's own image providers (Jump Start's, TMDB and Fanart.tv among them) for the posters, backdrops and logos that the quality check found missing (thumbnails for episodes). `POST /JumpStart/Metadata/Artwork/FillMissing?kind=&approved=true` (administrator only; 409 without approval, 400 for an unknown kind) takes the incomplete items that lack one of those images, least complete first, and queues at most 200 per request through `IMissingArtworkRefresher`; the response says how many were queued and how many are left. `JellyfinMissingArtworkRefresher` queues a low-priority refresh with metadata mode None, image mode Full and no replacement, so Jellyfin downloads only the image types an item lacks and keeps every existing image and all metadata. No media file moves; if a library saves artwork into media folders, Jellyfin writes the new images there, which the confirmation says. A series refresh also checks its seasons and episodes, as Jellyfin's own refresh does. The quality report now counts `MissingArtwork` | `Api/MetadataController.cs`, `Jellyfin/JellyfinMissingArtworkRefresher.cs`, `Api/ArtworkRefreshResponse.cs`, `Configuration/configPage.html` | ✅ 4 controller tests (no approval, which items and in what order, the 200 cap, unknown kind), a refresh-options test, the report count; the button and its dialog checked in jsdom (cancel, confirm, refusal). Not run on a real library yet |

### Phase 11 — GitHub automation (built 2026-12-18)

| Item | Location | Verified |
|---|---|---|
| Release package and manifest: `scripts/release_tools.py` (Python standard library only) builds `jumpstart_X.Y.Z.0.zip` with `meta.json` and the DLLs listed under `artifacts` in `build.yaml` at its root, with a fixed date inside the ZIP so the same inputs give the same MD5; writes the MD5 and SHA-256 files and release notes (the CHANGELOG entry, install steps, checksums); adds a version to a Jellyfin repository manifest without ever replacing a published version; and checks a downloaded ZIP against its MD5. A release needs a `## [X.Y.Z]` CHANGELOG entry that is the newest released one; a dry run uses Unreleased. `build.yaml` now has `imageUrl` (the icon on `raw.githubusercontent.com`). `jprm` is not used: the script is short and needs nothing installed | `scripts/release_tools.py`, `build.yaml` | ✅ 11 unit tests (`scripts/test_release_tools.py`, run in CI on Ubuntu). ✅ Live on Jellyfin 12.4 (2026-12-18): a manifest written by the tool, served locally, was added as a repository; the catalog listed Jump Start 0.1.0.0, the install accepted the MD5 and fetched the icon, and after a restart the plugin was Active and its API answered |
| `release.yml`: on a tag `vX.Y.Z` it checks the tag is on `main` and matches every version, restores locked, builds, runs all tests and the packaging tests, packages, creates the GitHub Release (pre-release for 0.x) with the ZIP and checksums, downloads the ZIP again and compares its MD5, then adds the version to `manifest.json` on the `gh-pages` branch. Only the publish job has `contents: write`. Started by hand it is a dry run that uploads the package as a workflow artifact and publishes nothing. A re-run after a later step failed keeps the release that exists | `.github/workflows/release.yml` | ✅ `actionlint` clean. ✅ Dry run on GitHub (run 50231219927, 2026-12-18): build, tests, packaging tests and package passed, the 334 KB package was uploaded, and the publish job was skipped. A real tag waits for the owner's go-ahead |
| `code-quality.yml`: `actionlint` with `shellcheck` on every workflow, and `dotnet list package --vulnerable --include-transitive` read by `scripts/check_vulnerable_packages.py` (fails on High or Critical and on any reported problem; Low and Moderate are warnings); on pull requests, `main` and weekly. Running it before this change found a real fault: CI's documentation-only detection piped `echo` into `grep -q` under `pipefail`, which could end the pipeline with a broken-pipe status and skip the build on a code change; it now reads a here-string. `dependency-review.yml` was decided against (DEVELOPMENT_PLAN §4) | `.github/workflows/code-quality.yml`, `scripts/check_vulnerable_packages.py`, `.github/workflows/ci.yml` | ✅ 6 unit tests; `actionlint` 1.7.12 with `shellcheck` 0.12 clean; the listing on this repository reports no known vulnerabilities |
| Community files: `CONTRIBUTING.md` (points to AGENTS.md for the rules, which apply to people and agents alike), `SECURITY.md` (private reports through GitHub's **Report a vulnerability**, no personal address; scope: lost or overwritten media, leaked credentials, endpoints open to non-administrators), `CODE_OF_CONDUCT.md` (Contributor Covenant 2.1 by reference), issue forms for bugs (asks whether media files were affected and warns against pasting keys) and ideas, blank issues off, and a pull request template with the safety checklist. Dependabot (NuGet and Actions) was already in place | `CONTRIBUTING.md`, `SECURITY.md`, `CODE_OF_CONDUCT.md`, `.github/ISSUE_TEMPLATE/`, `.github/pull_request_template.md` | ✅ issue forms parse as YAML. Whether **Report a vulnerability** shows depends on private vulnerability reporting being on in the repository settings (owner) |

## Build status and test results (local, 2026-12-18, branch `claude/jumpstart-phase6-skpccx`)

- `dotnet build JumpStart.slnx -c Release --no-restore`: succeeded, 0 warnings, 0 errors (Jellyfin 12.0.0).
- `dotnet format JumpStart.slnx --verify-no-changes --no-restore`: clean.
- `dotnet test JumpStart.slnx -c Release --no-build`: 635 passed, 0 failed, 0 skipped (Linux).
- Provider tests use **synthetic** fixtures written from the TMDB, OMDb, Trakt, AniList, Fanart.tv and TheTVDB API references (`tests/fixtures/providers/README.md`), not recorded responses. They will be compared with real responses during the live smoke test.
- Live check on Jellyfin 12.4.0 built from the `v12.4` source tag (2026-12-18, no web client): the plugin loads, migrations 1–4 apply, `Health`, `Secrets`, `Providers` and the configuration page answer; without a token the API returns 401; a saved key shows only as set and appears in no log or configuration file; `Providers/{source}/Test` returns a plain message without a key and on a connection failure. TMDB and OMDb were not reachable from the build environment, so no live provider call and no live move were made. This check found the plan failure fixed under Fixed in the changelog, and that approving an item of a plan just made returned 404 because the plan was never stored (also fixed).
- Live spikes on Jellyfin 12.4.0: S1–S6 passed for items with a shared provider ID. See [JELLYFIN_INTEGRATION.md §7](docs/JELLYFIN_INTEGRATION.md#7-phase-2-spike-verify-before-building-on-it). Phase 12 live checks (2026-12-18), with generated videos and test answers placed in the provider cache because TMDB cannot be reached from the build environment: a watched movie with no provider ID kept its watched status through a move and its undo; an inbox file moved into the Movies root and was undone, with the same SHA-256 before and after; two inbox files of the same movie in the same quality were flagged as duplicates; execution was refused with dry run on, without approval, after the file changed, and for a non-administrator (403 on every Jump Start endpoint tried); closing the request during a move did not stop it (the move finished and Jellyfin found the file); planning 10,000 movies with subtitles took about 2 seconds with a stand-in provider.

## Architecture decisions

ADR-001 … ADR-014 in [docs/ARCHITECTURE.md §11](docs/ARCHITECTURE.md#11-architecture-decision-records). ADR-012 (license) confirmed: GPL-3.0-or-later, Ajie Wibowo. ADR-013 (credentials separate from configuration) added in Phase 2.

Phase 2 correction: Dependabot ignores `Jellyfin.*` and `Microsoft.Data.Sqlite` (server-provided; bumping them would raise the minimum Jellyfin version). See DEVELOPMENT_PLAN §3.

## Known issues / open verifications

- **A move or undo keeps the browser waiting up to two minutes.** The request returns after Jellyfin has found the file at its new path (about 105 seconds in the live check), because watch data is restored then. If the browser or a proxy in front of Jellyfin gives up first, the dashboard shows an error, but the move still finishes; the History tab shows the result. An undo that returns a file to the inbox no longer waits (2026-12-18).
- Dashboard JavaScript has been checked only in jsdom against a mocked `ApiClient` (2026-12-18). It has not run in a real browser on a Jellyfin server, so Jellyfin's own `ApiClient`, styles and dialogs are unverified.
- **A prepared plan is lost on restart.** Automatic mode keeps its inbox plan in memory. After a restart the Organize tab says so, and the next full scan plans the inbox again.
- **Approved items stay in a prepared plan.** The Organize tab opens the plan as it was prepared; items moved since then fail with a plain message when approved again. Making a new plan shows the current inbox.
- **Settings without effect.** These are stored and shown on the dashboard, but no code acts on them: `EnableAutomaticRenameMove` and `RequireApproval` (automatic mode never moves, ADR-015).
- **Inbox on another volume.** With the default `KeepSource`, the verified copy leaves the original in the inbox, so the next plan lists it again as a collision. `RemoveSourceAfterVerification` avoids this. Harmless for manual use; automatic mode must handle it (see Next actions).
- **A new library's first scan adds every film.** With "Plan new library items" on, adding a whole library to Jellyfin makes one large plan for it (at most 10,000 waiting items are kept). Nothing moves without approval.
- **Anime in the inbox** goes to the TV or Movies root. The inbox never targets the Anime root.
- **A download that pauses with no sign of activity can look finished.** If a download client keeps no partial-download marker (`.part` and similar) and does not hold the file open, a pause longer than the stability checks plus the settle delay (about a minute with the default settings) makes the file look finished. Automatic mode then only plans it; nothing moves without approval, and the executor checks the file's fingerprint before a move. The soak test shows this case.
- **One unexplained test failure.** `RecoveryService_CrashAfterRollbackStepJournalCommitFinishesTheProvenRestore` failed once on 2026-12-18 in a full run and then passed in 29 further full runs. The error message was not captured, so the cause is unknown. If it fails again, save the output first. One thing to check: `TempDirectory.Dispose` calls `SqliteConnection.ClearAllPools()`, which affects every test running in parallel. On 2026-12-18 another full run (397 tests, while adding `InboxSoakTests`) had one failure whose name was not captured; the next 29 full runs passed. Save the whole test output of every run.
- **Fixed race in the inbox queue (2026-12-18).** `InboxWatcherServiceTests.FinishedDownloadIsHandedOnOnlyAfterItsMarkerGoes` timed out once on GitHub (latest-Jellyfin job, PR #26). Cause: a recheck that fell due while the worker was still checking the same file was taken from the pipeline and then refused by the channel, so it was lost until the 10-minute scan. The channel now queues such a path again when its check ends (`InboxPipelineTests.ChannelRunsAPathAgain_WhenItIsOfferedWhileBeingProcessed`). Watch for the test failing again.
- Credentials are stored unencrypted (file mode 0600 on Unix) by decision (ADR-016): encryption with a key on the same disk would not protect them, and a key ring lost on restart would make every stored key unreadable.
- **Live smoke test with real TMDB and OMDb keys not done** (Phase 4 exit criterion). Needs the owner to enter their own keys on the dashboard; keys are never shared in chat.
- **IMDb ratings file not yet downloaded for real.** The build environment cannot reach `datasets.imdbws.com`, so the import was tested with generated files only. Importing 1.6 million generated rows took about 2.4 seconds and the database grew to about 90 MB (two slots).
- Not implemented yet: `metadata_history` table (Phase 9).
- Jellyfin enforces locked fields; provenance can record a value Jellyfin then kept locked (see JELLYFIN_INTEGRATION §3).
- repo.jellyfin.org publishes no checksums; the dev-server script pins hashes recorded at first download.
- GitHub Pages is not switched on yet. Before the first release the owner (or an agent with the owner's go-ahead) sets Pages to publish the `gh-pages` branch; the manifest address is then `https://underdoux.github.io/JumpStart/manifest.json`.
- The GitHub social preview must be uploaded by hand in the repository settings (no API).

## Blockers

None. Resolved on 2026-12-07: the repository was recreated with the rewritten history and made public (approved by the owner).

Waiting on the owner, but not blocking development:
- Upload the social preview by hand (Settings → Social preview → `branding/social/github-social-preview.png`).
- TMDB and OMDb API keys for the live smoke test (entered by the owner on the dashboard).
- The two open questions about automatic mode under Next actions, item 1.

## Owner decisions

Newest first. Older ones are in [PRD §5](docs/PRD.md#5-confirmed-product-decisions-not-open-for-re-decision) and the ADRs.

| Date | Decision |
|---|---|
| 2026-12-18 | Build the option to remove the original after a verified cross-volume copy; it stays off until the owner turns it on |
| 2026-12-18 | Coding agents merge their own pull requests once all required checks pass, and carry on through the remaining phases without asking; publishing a release and any feature that deletes media files still need the owner |
| 2026-12-18 | Files are moved one at a time; the unused `MaxConcurrentFileOperations` setting is removed |
| 2026-12-18 | Automatic mode only prepares a plan; every move waits for approval on the Organize tab (ADR-015) |
| 2026-12-18 | Inbox files move into the Movies and TV roots, not within the inbox (ADR-014) |
| 2026-12-18 | Nothing stays deferred: finish the deferred items (starting with `ItemAdded`) before the rest of Phase 9 |
| 2026-12-18 | `ItemAdded` handling comes after the inbox pipeline and is off by default; like automatic mode it only plans |
| 2026-12-17 | Watched status without a shared provider ID: snapshot and restore (option A) |
| 2026-12-07 | GPL-3.0-or-later; public repository |

## Next actions

Work from the top. Each numbered item is one PR unless it says otherwise.

### 1. Automatic inbox pipeline (Phase 8)

Goal: a finished download in the inbox is planned and moved without a person, but only when nothing about it is doubtful. Design: [ARCHITECTURE §7–8](docs/ARCHITECTURE.md#7-execution-modes-one-pipeline).

1. ~~**Stability monitor.**~~ Done: `FileStabilityMonitor` (see the Phase 8 table). The `.jumpstart-ready` marker and retry with backoff belong to the watcher and queue.
2. ~~**Inbox watcher.**~~ Done: `InboxWatcherService`.
3. ~~**Queue.**~~ Done: `InboxWorkChannel` and `InboxPipeline`. The gate replaces `LoggingStableFileHandler` as the `IStableFileHandler`.
4. ~~**Approval gate.**~~ Done as the owner decided (ADR-015): automatic mode prepares a plan with `InboxReviewService`, and a person approves every move on the Organize tab.
5. ~~**Execution.**~~ Not needed: automatic mode never executes.
6. ~~**Scheduled task.**~~ Done as "Plan the inbox": it prepares an inbox plan for approval and never moves a file. It has no default schedule.
7. **Tests:** ~~soak test with simulated slow downloads~~ done (`InboxSoakTests`); it also covers growing files and duplicate events. Restart with queued work is done too: a restart forgets the queue and the prepared plan, and the startup scan finds the files again.

8. ~~**`ItemAdded`.**~~ Done: `LibraryReviewService` plans films and episodes Jellyfin adds to a library root, off by default. It only plans.

A retained source (inbox on another volume) stays in the inbox and is planned again after a change or a restart. `InboxReviewService` skips a file that is unchanged since its last plan, which covers the scan every 10 minutes.

### 2. Live checks on the dev server

Can run at any time. Use a throwaway library with generated files.

- Walk through the dashboard's Organize, History, Ratings and Maintenance tabs in a real browser: plan, move, undo, the dry-run block, the inbox queue, an item's ratings, clearing the cache, and keyboard only.

### 3. Owner tasks

- Enter TMDB and OMDb keys on the dashboard, so the live smoke test (movie, series, season, episode) can run.
- Upload the social preview by hand.
- Open the Organize and History tabs on a Jellyfin server and say whether they read clearly.

### 4. Unfinished items (owner, 2026-12-18: finish these before the rest of Phase 9)

One PR each, in this order. A change to a safe default, or anything that deletes a source file, needs the owner's approval first.

- ~~`MaxConcurrentProviderRequests`~~ done: at most that many provider requests are in flight at once, across all providers.
- ~~`MaxConcurrentFileOperations`~~ removed: the owner chose to keep moving one item at a time, so the setting, which had no effect, is gone. A settings file that still holds it loads as before.
- ~~`PreserveExistingMetadata`~~ done: in a refresh Jellyfin starts by itself, Jump Start returns the item's current value for every filled field (ratings excepted), so its result changes nothing already filled in. Limits: Jellyfin marks Identify as automatic too, so Identify keeps old values until "Refresh metadata" with "Replace all metadata"; a provider below Jump Start in the fetcher order can still change a field (JELLYFIN_INTEGRATION §3).
- ~~Preview before the first run~~ done: every move already needs a stored plan (the preview) and an explicit approval, which is stricter than one preview per root. FILE_OPERATION_SAFETY §3 now states the rule the code enforces.
- ~~Restore watch data for executions and rollbacks interrupted by a crash~~ done: recovery records the restore as owed (migration 6) and the background retry finishes it once Jellyfin finds the file.
- ~~Provider cache: 30-day lifetime for ended series, purge when a provider is disabled, bypass on "Replace all metadata"~~ done: Jellyfin does not tell a provider which refresh mode was chosen, so every refresh started from the dashboard fetches fresh data (PROVIDER_ANALYSIS §6).
- ~~Runtime, episode and air-date matching signals~~ done. Limits: the runtime check runs only for organizer movie files whose search stays uncertain (Jellyfin's own metadata refresh does not compare runtimes), and an episode named by date is found only when exactly one episode aired that day.
- ~~The `(Parameter 'value')` ending on a rejected credential~~ done: the dashboard now shows only the plain reason.
- ~~Credential encryption~~ decided against (ADR-016): a key on the same disk adds no protection, and a lost key ring would make every stored key unreadable.
- ~~`CrossVolumeSourcePolicy = RemoveSourceAfterVerification`~~ built on 2026-12-18 at the owner's request, off by default: removal after every step is verified, copy-back on rollback, injected-crash tests.

### 5. Later

- Phase 9 dashboard: every section of PRD D-1 now has a place (Overview = Status, Providers, rating settings and Organizer settings on the Settings tab; Preview = Organize; Queue on Organize; History; per-item ratings and field sources on the Ratings tab; Maintenance). What is left is the real-browser walkthrough under item 2, Live checks.
- Phase 10, one PR each: ~~Trakt ratings~~ done; ~~AniList~~ done (scores only; AniList numbering for absolute-numbered anime is a separate item); ~~Fanart.tv artwork~~ done; ~~TheTVDB~~ done (series and episodes; absolute ordering is the separate item below); ~~metadata quality score and missing-data list (M-13)~~ done; ~~duplicate candidates (O-12)~~ done (within a plan and against the destination folder); ~~artwork management~~ done (fetch missing images).
- Absolute-number anime ordering, which needs an authorized provider (left over from Phase 10).
- Phase 11: built. Left for the owner: switch on GitHub Pages for the `gh-pages` branch before the first release, and optionally private vulnerability reporting.
