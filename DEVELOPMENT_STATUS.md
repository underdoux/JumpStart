# Development Status

> Read this file and inspect the source tree before continuing work in a new session. A feature counts as implemented only if its code and tests exist; documentation alone does not count.

**Last updated:** 2026-12-17
**Current phase:** Phase 6 done (execution surface complete) · Phase 7 Sidecars done · Phase 8 Automatic processing → **in progress**
**Next phase:** Inbox watcher, stability check, `ItemAdded` handling and the scheduled-task pipeline for automatic mode; then a comprehensive end-to-end test pass.
**Latest on `main`:** PR #5 (preflight destination permissions and free space) merged 2026-12-08; Linux, Windows and latest-Jellyfin CI green.

## Project identity

| Item | Value |
|---|---|
| Product | Jump Start — Jellyfin Metadata Enricher & Intelligent Media Organizer |
| Namespace / assembly | `JumpStart` / `JumpStart.dll` |
| Plugin GUID | `869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2` (permanent) |
| Version | 0.1.0 (unreleased) |
| Target | Jellyfin 12.x, compiled against 12.0.0, `targetAbi 12.0.0.0`, `net10.0` |
| Repository | https://github.com/underdoux/JumpStart (**public** since 2026-12-07), default branch `main` |
| Branches | `main` (Phases 1–5 and Phase 6 executor baseline; protected: pull request plus Linux and Windows CI checks required) |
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
| Dashboard page (status, safety settings, write-only credentials) | `Configuration/configPage.html` | served by Jellyfin 12.4 (S1); **JavaScript not yet exercised in a browser** |
| DI registration, startup hosted service | `ServiceRegistrator.cs`, `BackgroundJobs/StartupService.cs` | ✅ live server (S3) |
| SQLite database: integrity check, quarantine, backup, migrations | `Storage/JumpStartDatabase.cs` | ✅ 10 tests |
| Credential store (separate from config, 0600, no logging of values) | `Storage/FileSecretStore.cs` | ✅ 15 tests |
| Admin-only API: Health, Secrets | `Api/JumpStartController.cs` | ✅ controller tests + live 401/403/200 checks (S2) |
| Core: `ConfidenceScore`, `ConfidenceLevel`, `SecretKind`, `CrossVolumeSourcePolicy`, `ISecretStore` | `Core/` | ✅ |
| Architecture tests (Core isolation, file-mutation confinement, no overwrite, version/GUID/ABI sync) | `tests/.../Architecture` | ✅ and verified to fail on injected violations |
| CI workflow, Dependabot | `.github/` | ✅ CI green on GitHub (Linux, Windows, latest-Jellyfin job) |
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
| `ArtworkDownloader` (HTTPS allow-list `image.tmdb.org`) | `Providers/Http/` | ✅ |
| TMDB adapter (movies, series, seasons, episodes; v3 key or v4 token) | `Providers/Tmdb/` | ✅ synthetic fixtures; ✅ live 401 handling |
| OMDb adapter (details by IMDb ID; IMDb, Rotten Tomatoes, Metacritic ratings; daily quota and invalid-key handling) | `Providers/Omdb/` | ✅ synthetic fixtures |
| `ProviderHealthMonitor` | `Health/` | ✅ |
| SQLite migration 1: `provider_cache`, `ratings`, `provenance`, `identifications`; cache with LRU size cap; enrichment store | `Storage/` | ✅; ✅ migration applied on live server |
| Jellyfin providers: Movie, Series, Season, Episode, Image (`Jump Start`) | `Jellyfin/` | ✅ mapping tests; ✅ listed and enabled on live Jellyfin 12.4 |
| Admin API: `GET /JumpStart/Providers`, `POST /JumpStart/Providers/{source}/Test`, `GET /JumpStart/Items/{itemId}/Ratings` | `Api/MetadataController.cs` | ✅ controller tests; ✅ live |
| Settings: provider switches, minimum confidence (80), rating sources, Unified Score weights, cast limit, cache size, field priorities | `Configuration/` | ✅; ✅ live save with normalization |
| Dashboard: Metadata section and Providers section with connection test buttons | `Configuration/configPage.html` | served by Jellyfin 12.4; **JavaScript not yet exercised in a browser** |
| Architecture tests: domain layers (Core, Matching, Aggregation, Ratings) free of Jellyfin/IO; secrets read only by `Providers/` and `Storage/` | `tests/.../Architecture` | ✅ verified to fail on injected violations |

Live checks on Jellyfin 12.4 (2026-12-07): migration 1 applied (schema version 1); Jump Start listed among Movie, Series, Season, Episode and image fetchers; `Providers` and `Test` endpoints answer; a deliberately invalid TMDB key in a test library ("JS Test Movies", one generated 1-second video) produced TMDB's real 401, handled as a warning, with the key absent from logs and databases (only in `secrets.json`, mode 0600). The invalid key was removed afterwards.

### Phase 5 — Organizer foundation (planning surface implemented; identification coverage remains open)

| Item | Where | Tested |
|---|---|---|
| Read-only scan → filename/folder parsing → media classification → metadata enrichment → destination plan | `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ isolated temporary-directory tests |
| Movie folder/file plan and associated sidecar rename | `MediaOrganizer/Planning/` | ✅ |
| Confidence threshold review state; unsafe provider title sanitization; existing destination collision | `MediaOrganizer/Planning/`, `FileOperations/` | ✅ |
| Movie year/title parsing, episode folder parsing, multi-episode endings, specials, and TV-root classification rules | `MediaOrganizer/Parsing/`, `MediaOrganizer/Classification/` | ✅ 7 corpus cases |
| Series-first lookup and episode destination planning with season/episode title | `MediaOrganizer/Planning/` | ✅ |
| Episode planner preserves S00 special numbering; anime absolute numbering without a verified order stays for review | `MediaOrganizer/Planning/` | ✅ |
| Multiple video qualities target separate filenames; existing versions are not overwritten | `MediaOrganizer/Planning/`, `FileOperations/` | ✅ |
| Jellyfin stack resolver preserves movie part indices in distinct planned names | `MediaOrganizer/Scanner/`, `MediaOrganizer/Planning/`, `MediaOrganizer/NamingTemplates/` | ✅ |
| Sidecar grouping, incomplete-download detection, link skipping, maximum scan depth and access-denied reporting | `MediaOrganizer/Scanner/` | ✅ isolated filesystem tests (permission case on Linux non-root) |
| A sidecar destination occupied by a directory blocks the complete plan | `MediaOrganizer/Planning/` | ✅ |
| Configurable roots, six validated templates, bounded scan size, Dashboard fields | `Configuration/`, `MediaOrganizer/NamingTemplates/` | ✅ configuration and planner tests |
| Plan leaves source files untouched | `MediaOrganizer/Planning/` | ✅ |

The read-only planner and its current corpus are implemented. Same-media collision classification remains conservative: matching or unknown collisions stay in manual review because the planner has not yet verified both files against the same external identity. Absolute-number anime metadata remains pending an authorized ordering provider; unmatched episodes stay in review rather than being treated as season numbering.

### Phase 6 — Safe Rename + Move (in progress)

| Item | Where | Tested |
|---|---|---|
| SQLite v2 operation and ordered-step journal; updates require exactly one existing row | `Storage/` | ✅ migration and executor tests |
| Explicit approval, manual-organization enabled, dry-run disabled, configured-root match, plan membership, and stale size/mtime rejection | `FileOperations/SafeFileOperationService.cs` | ✅ temporary-directory tests |
| Canonical root confinement, symbolic-link escape checks, duplicate source/destination checks, and preflight collision rejection | `FileOperations/` | ✅ planner/executor tests |
| Same-volume move without overwrite, SHA-256 verification, and reverse-order rollback | `FileOperations/` | ✅ injected sidecar failure test |
| Cross-volume temp copy, durable flush, hash/size verification, atomic publish, timestamp preservation, source retained | `FileOperations/` | ✅ simulated cross-volume test |
| Destination permission probe before journaling; available destination space check before cross-volume staging; safe failure rolls back created folders | `FileOperations/` | ✅ fake permission/capacity failures and physical probe checks in isolated temp-directory tests |
| Startup audit reconciles interrupted file moves only when size, mtime, and SHA-256 prove the outcome; removes only its own unpublished staging copy when the source is proven intact, leaves ambiguous files untouched, and marks the operation `NeedsAttention` | `BackgroundJobs/OperationRecoveryService.cs`, `FileOperations/` | ✅ simulated crash tests for same-volume move and cross-volume publish |
| Fault injection after journal begin/intent/result commits, directory creation, staged-copy verification, retained-source verification, publish verification, rollback movement/verification/commit, retained-copy deletion during rollback, and created-folder removal during rollback | `FileOperations/`, tests | ✅ temporary-directory recovery tests (crash-matrix review 2026-12-17) |
| Crash-matrix gaps closed (2026-12-17): folder-creation intent journaled before creating, one folder step per missing level, watched-state capture/merge/restore (synchronizer and executor, including refusal on a failed read, `SyncPending` retry and rollback), migration 3, recovery removes Jump Start's own unpublished staging copy when the source is proven intact, a failed execution's rollback is journaled as `RollingBack` and is reconciled after a crash, retained cross-volume copies are deleted (not moved) on rollback, and a proven-complete interrupted rollback is finished by recovery (empty created folders removed, `RolledBack`) | `FileOperations/SafeFileOperationService.cs`, `FileOperations/IFileOperationGateway.cs`, `MediaOrganizer/Planning/OrganizationPlanner.cs` | ✅ 292 tests |
| Jellyfin monitor notifications on affected file paths, targeted refresh, rediscovery polling, and `ReattachUserDataAsync`; unresolved refreshes persist as `SyncPending` and retry in a background service after startup | `FileOperations/JellyfinFileLibrarySynchronizer.cs`, `BackgroundJobs/LibrarySynchronizationRecoveryService.cs`, `Storage/` | ✅ 272 tests; ✅ live S5/S6 with a shared TMDb ID; watched state is not preserved by Jellyfin when the item has no shared provider ID |
| Watched-state snapshot and restore for items without shared provider IDs (owner chose option A, 2026-12-17): SQLite migration 3 `operation_user_data`; capture via `IUserDataManager` before journaling, refusal to move when Jellyfin has the item but the read fails, merge-only restore after rediscovery, `SyncPending` retry restores from the journal, manual rollback carries the data back | `FileOperations/JellyfinFileLibrarySynchronizer.cs`, `FileOperations/SafeFileOperationService.cs`, `Storage/` | ✅ 302 tests; live repeat of S5/S6 still to do |
| Operation history: journal query, `GET /JumpStart/Operations` (newest first, paged) and `GET /JumpStart/Operations/{id}` (ordered steps), admin-only | `Storage/SqliteOperationJournal.cs`, `Api/JumpStartController.cs` | ✅ controller tests |
| Manual rollback of a `Completed`/`SyncPending` operation via `POST /JumpStart/Operations/{id}/Rollback?approved=true`; every destination is verified against its journaled SHA-256, an occupied original path aborts without overwrite, empty created folders are removed, and the operation becomes `RolledBack` or `NeedsAttention` | `FileOperations/SafeFileOperationService.cs` | ✅ restore, occupied-original refusal, dry-run refusal, changed-root refusal, executing-state refusal, unknown-id tests |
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

The execution service's only filesystem entry points remain the internal executor path; the rollback endpoint is the first API surface that can move files, and it requires `approved=true`, manual organization enabled, dry run off, a currently configured root, and fingerprint verification of every file. Startup recovery reconciles only clearly proven outcomes in the journal. During an interrupted execution its only filesystem change is removing Jump Start's own unpublished staging copy when the source is proven intact; the operation still becomes `NeedsAttention`. An interrupted rollback whose every file step is proven restored is finished by recovery (empty created folders removed, `RolledBack`); anything ambiguous stays `RollingBack` for an approved retry. A successful filesystem move is not rolled back when Jellyfin refresh fails; it remains `SyncPending` for a background retry after startup. Cross-volume source removal is not implemented, even when the setting requests it. Watched state for items without shared provider IDs is now snapshotted and restored ([docs/WATCHED_STATE_CONTINUITY.md](docs/WATCHED_STATE_CONTINUITY.md)). Still open in Phase 6: a live repeat of S5/S6 with the no-provider-ID control item, and restoring watch data for executions or rollbacks interrupted by a crash.

## Build status (local, 2026-12-17, after the crash-matrix review)

CI on `main` (commit `9d0f243`, PR #5 merge): Linux, Windows and latest-Jellyfin 12.x compatibility jobs all passed.

- `dotnet build JumpStart.slnx -c Release --no-restore`: succeeded, 0 warnings, 0 errors (Jellyfin 12.0.0).
- Compatibility build against Jellyfin 12.4.0: succeeded, 0 warnings in post-merge CI.
- `dotnet format JumpStart.slnx --verify-no-changes --no-restore`: clean.

## Test results (local, 2026-12-17)

- 302 passed, 0 failed, 0 skipped (Linux), including planner, scanner, parser/classification, configuration, executor, journal, rollback refusal, injected crashes across journal, directory, staging, publish, verification and rollback boundaries, partial-temp preservation, destination permission and free-space preflight, Jellyfin adapter, reattachment-failure handling, library-sync pending/retry, operation history endpoints, completed-operation rollback (restore, occupied-original refusal, dry-run refusal, changed-root refusal), interrupted-rollback reconciliation and approved retry, crash during a failed execution's rollback, retained-copy deletion and created-folder removal during rollback, staging-copy cleanup when the source is intact or kept when it changed, one folder step per missing level, watched-state capture/merge/restore (synchronizer and executor, including refusal on a failed read, `SyncPending` retry and rollback), migration 3, organization plan/execute endpoints, Phase 7 sidecar handling (folder artwork, trickplay skip, one-operation sidecar moves), and v1-to-v2 migration tests.
- Provider tests use **synthetic** fixtures written from the TMDB and OMDb API references (`tests/fixtures/providers/README.md`), not recorded responses. They will be compared with real responses during the live smoke test.
- GitHub Actions on PR #1 (Phase 3): Linux 62 passed; Windows 61 passed + 1 skipped (Unix file-mode test, by design); latest Jellyfin (12.4.0) 61 passed.
- GitHub Actions on the Phase 2 pull request (old repository): Linux 62 passed; Windows 61 passed + 1 skipped (Unix file-mode test, by design); latest Jellyfin (12.4.0) 61 passed.
- Live spikes on Jellyfin 12.4.0: S1–S6 passed for the supported provider-ID case. The latest plugin build loaded and applied migration 2; the temporary sync probe was removed. A no-provider-ID control did not retain watched state. See [JELLYFIN_INTEGRATION.md §7](docs/JELLYFIN_INTEGRATION.md#7-phase-2-spike-verify-before-building-on-it).
- PR #3 merged to `main`; its Ubuntu, Windows, and Jellyfin 12.x compatibility jobs passed. See [PR #3](https://github.com/underdoux/JumpStart/pull/3).
- PR #4 (interrupted-operation reconciliation + Jellyfin sync) and PR #5 (destination permission and free-space preflight) merged to `main` on 2026-12-08; all CI jobs passed. See [PR #4](https://github.com/underdoux/JumpStart/pull/4), [PR #5](https://github.com/underdoux/JumpStart/pull/5).

## Architecture decisions

ADR-001 … ADR-013 in [docs/ARCHITECTURE.md §11](docs/ARCHITECTURE.md#11-architecture-decision-records). ADR-012 (license) confirmed: GPL-3.0-or-later, Ajie Wibowo. ADR-013 (credentials separate from configuration) added in Phase 2.

Phase 2 correction: Dependabot ignores `Jellyfin.*` and `Microsoft.Data.Sqlite` (server-provided; bumping them would raise the minimum Jellyfin version). See DEVELOPMENT_PLAN §3.

## Known issues / open verifications

- **S5/S6 limitation:** a generated movie with a shared TMDb ID was rediscovered at its new path and retained `Played=true`/`PlayCount=1` after the move. A control item without a provider ID became unwatched; Jellyfin has no shared user-data key for `ReattachUserDataAsync` in that case. Jump Start now snapshots and restores watch data itself for that case (2026-12-17); this has unit coverage and still needs a live repeat of S5/S6. See [JELLYFIN_INTEGRATION.md §5](docs/JELLYFIN_INTEGRATION.md#5-library-synchronization-after-rename--move).
- Dashboard JavaScript has not been exercised in a browser yet (the page is served correctly).
- Credentials are stored unencrypted (file mode 0600 on Unix). Encryption with ASP.NET Core Data Protection is not implemented; it depends on whether the server registers it.
- A rejected credential returns a message ending in `(Parameter 'value')`; cosmetic.
- **Live smoke test with real TMDB and OMDb keys not done** (Phase 4 exit criterion). Needs the owner to enter their own keys on the dashboard; keys are never shared in chat.
- IMDb dataset import (optional, M-4, P1) is deferred to Phase 10. IMDb ratings come from OMDb meanwhile.
- Not implemented yet: `metadata_history` table (Phase 9), runtime / episode / air-date matching signals (Phase 5 identification work), 30-day cache for ended series, cache purge when a provider is disabled, cache bypass on "Replace all metadata".
- Jellyfin enforces locked fields; provenance can record a value Jellyfin then kept locked (see JELLYFIN_INTEGRATION §3).
- repo.jellyfin.org publishes no checksums; the dev-server script pins hashes recorded at first download.
- Manifest `imageUrl` is not set yet; it needs the public URL of `branding/icons/jumpstart-icon.png` (Phase 11).
- The GitHub social preview must be uploaded by hand in the repository settings (no API).

## Blockers

None. Resolved on 2026-12-07: the repository was recreated with the rewritten history and made public (approved by the owner).

Pending owner decisions (not blocking development):
- License variant: implemented as GPL-3.0-or-later; switch to GPL-3.0-only if that was intended.
- Upload the social preview by hand (Settings → Social preview → `branding/social/github-social-preview.png`).
- TMDB and OMDb API keys for the live smoke test (entered by the owner on the dashboard).

## Next actions

1. Repeat live spike S5/S6 with the no-provider-ID control item to confirm the watched-state snapshot and restore on Jellyfin 12.4; then cover crash-interrupted executions and rollbacks. Absolute-number anime metadata still needs an authorized ordering provider.
2. Build the Dashboard surface in the order of [docs/DASHBOARD_ORGANIZER_PLAN.md](docs/DASHBOARD_ORGANIZER_PLAN.md), starting by exercising the existing page JavaScript in a browser; settle its open questions with the owner.
3. Owner enters TMDB and OMDb keys; run the outstanding live smoke test (movie, series, season, episode) and compare responses with the synthetic fixtures.
4. Phase 8: inbox watcher, stability check, `ItemAdded` handling and the scheduled-task pipeline for automatic mode.
