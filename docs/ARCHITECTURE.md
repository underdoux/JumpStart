# Jump Start — Architecture

**Status:** target design from Phase 1, updated as phases land. Parts that do not exist yet are marked *(planned)*; [DEVELOPMENT_STATUS.md](../DEVELOPMENT_STATUS.md) lists what is built. Sections marked *(spike)* depend on the Phase 2 verification list in [JELLYFIN_INTEGRATION.md §7](JELLYFIN_INTEGRATION.md#7-phase-2-spike-verify-before-building-on-it).

---

## 1. Technical feasibility summary

| Capability | Feasible? | How | Main risk |
|---|---|---|---|
| Native metadata providers | ✅ Verified interfaces | `IRemoteMetadataProvider<,>` per item type, aggregating internally | Admin must place Jump Start first in fetcher order |
| Field-level merge + provenance | ✅ | Inside the plugin; provenance in plugin DB | None significant |
| Multi-provider ratings | ⚠️ Partial in Jellyfin UI | Plugin store + dashboard; Jellyfin shows 2 native fields | Platform limit, documented |
| Rename + Move with journal/rollback | ✅ Implemented | `SafeFileOperationService`, `SqliteOperationJournal`, startup recovery audit | An interrupted execution is marked for manual inspection, not resumed |
| Targeted library sync | ✅ Implemented, checked live (S5) | `ILibraryMonitor` begin/complete, `ILibraryManager.FindByPath` polling | Jellyfin waits 45 s before it refreshes |
| Watched-state preservation after move | ✅ Implemented | `ILibraryManager.ReattachUserDataAsync`, plus a journaled snapshot and restore for items without a shared provider ID | The snapshot path and cross-volume moves are not checked live yet |
| Automatic mode | ✅ feasible *(planned)* | Inbox watcher + `ItemAdded` + scheduled tasks | Partial downloads → multi-signal stability check |
| Dashboard | ✅ *(spike S1, S2)* | Embedded HTML/JS pages + admin-only REST controllers | Must not restyle Jellyfin globally |
| Secure credential storage | ⚠️ Limited | No Jellyfin secret store; separate `secrets.json` (mode 0600 on Unix), write-only fields, redaction (ADR-013, ADR-016) | Keys are plain text on the server's disk, readable by the Jellyfin account and administrators |
| SQLite storage | ✅ *(spike S4)* | Server's own `Microsoft.Data.Sqlite` 10.0.14 | Version drift with future servers → pinned and CI-checked |

No requirement in the master brief is infeasible. Four need the documented workarounds above.

---

## 2. Architectural style

Clean Architecture inside **one plugin assembly, `JumpStart.dll`**, with layer boundaries enforced by an automated architecture test rather than by separate assemblies. One DLL keeps packaging and loading simple. The test (reflection over the built assembly) fails the build if a type in `JumpStart.Core.*` references `MediaBrowser.*` or `Jellyfin.*` namespaces, other than `Emby.Naming` (a pure parsing library with no server dependencies).

```
┌─────────────────────────────────────────────────────────────────────┐
│ Presentation      Dashboard pages (HTML/JS) · REST controllers      │
├─────────────────────────────────────────────────────────────────────┤
│ Jellyfin glue     Plugin · ServiceRegistrator · Jellyfin providers  │
│ (Integration)     · Library event listener · Scheduled tasks       │
│                   · LibrarySynchronizer                             │
├─────────────────────────────────────────────────────────────────────┤
│ Application       Pipelines: EnrichmentPipeline, OrganizePipeline   │
│                   · Job queues · Planner · Approval workflow        │
├─────────────────────────────────────────────────────────────────────┤
│ Domain (Core)     Models · Aggregation · Matching · Ratings ·       │
│                   Templates · Classification · Sidecar rules        │
├─────────────────────────────────────────────────────────────────────┤
│ Infrastructure    Provider adapters (HTTP) · SafeFileOperationService│
│                   · SQLite stores · Cache · Clock · FileSystem      │
└─────────────────────────────────────────────────────────────────────┘
        Dependencies point downward/inward through interfaces only.
```

Organizer filesystem changes are orchestrated by `SafeFileOperationService`, with file moves behind the internal `IFileOperationGateway`. A second architecture test restricts filesystem mutation to `FileOperations/` and Jump Start's own `Storage/`; no other namespace may mutate media files.

---

## 3. Component map

| Component | Responsibility | Key collaborators |
|---|---|---|
| `Plugin` | Entry point, configuration, dashboard pages | `BasePlugin<PluginConfiguration>`, `IHasWebPages` |
| `ServiceRegistrator` | Registers all services, hosted services, HTTP clients | `IPluginServiceRegistrator` |
| `JumpStart{Movie,Series,Season,Episode}Provider` | Jellyfin-facing providers that call the aggregation engine | `IRemoteMetadataProvider<,>` |
| `JumpStartImageProvider` | Image candidates merged across adapters: TMDB first, then each configured `IArtworkSourceAdapter` (so far Fanart.tv); poster, backdrop, logo, banner, thumb, clear art and disc | `IRemoteImageProvider` |
| `MetadataAggregationEngine` | Resolve identity → fetch → merge → collect ratings → store provenance and ratings. A rating provider without a shared ID (`ITitleRatingSourceAdapter`, so far AniList) gets TMDB's record and must answer only for an unambiguous name-and-year match | Adapters, `FieldMerger`, `FieldPriorityPolicy`, `IEnrichmentStore` |
| `MetadataQualityCalculator`, `MetadataQualityReader` | Score how complete an item's metadata is (0–100) and list what is missing; the reader takes the checks from the Jellyfin item, the calculator is framework-free | `MetadataController` (`GET /JumpStart/Metadata/Quality`) |
| `IMissingArtworkRefresher`, `JellyfinMissingArtworkRefresher` | Queue a Jellyfin refresh that downloads only the images an item lacks and replaces nothing | `MetadataController` (`POST /JumpStart/Metadata/Artwork/FillMissing`) |
| `UnifiedScoreCalculator`, `RatingSelector` | Unified Score; pick the values for Jellyfin's `CommunityRating` and `CriticRating` | Called by the aggregation engine (no separate rating service) |
| `ProviderHttpClient` | Cache → health check → token bucket (TMDB 20/s, Trakt 3/s, AniList 1 per 2 s, others 5/s) → GET, or POST with a JSON body for GraphQL (cache key: path plus the body's SHA-256), with retries; never logs URLs | `IProviderCache`, `ProviderHealthMonitor`, `IHttpClientFactory` |
| `MediaIdentificationEngine` | Candidates → confidence (title, year, kind, ambiguity) | `MatchScorer`, `TitleSimilarity` |
| `MediaScanner` | Read-only enumeration; attaches sidecars to their video | `PathValidator` |
| `MediaClassifier` | Movie / episode / special / extra / trailer / anime | Parser results, folder context, provider type |
| `NamingTemplate`, `NamingTemplateSet` | Parse, validate and render templates; sanitize | `TemplateValidator`, `FilenameSanitizer` |
| `OrganizationPlanner` | Build `OrganizationPlan` (ordered steps, sidecar names, collisions); route inbox items to a library root | Naming templates, `CollisionDetector`, `IMetadataEnricher` |
| `OrganizationController` | Admin API: read-only planning and approved execution of plan items | `OrganizationPlanner`, `SafeFileOperationService`, `PlanRegistry` |
| `SafeFileOperationService` | Execute explicitly approved plan items, verify, roll back completed steps, and roll back whole finished operations on explicit request | `IOperationJournal`, `IFileOperationGateway` |
| `OperationRecoveryService` | On startup, reconcile non-terminal journal entries | Journal, `SafeFileOperationService` |
| `JellyfinFileLibrarySynchronizer` | Suppress watcher, targeted refresh, confirm item, capture and restore watch data | `ILibraryMonitor`, `ILibraryManager`, `IUserDataManager` |
| `LibrarySynchronizationRecoveryService` | Retry `SyncPending` operations in the background after startup | `OperationRecoveryService` |
| `ProviderCachePurgeService` | Delete the cached responses of a turned-off provider at startup and on every settings save | `IProviderCache`, configuration |
| `InboxWatcherService` | Inbox watching (watcher plus a 10-minute scan) while automatic organization is on; queues paths and re-checks them until stable | `InboxWorkChannel`, `InboxPipeline`, `FileStabilityMonitor`, `IStableFileHandler` (`InboxReviewService`) |
| `InboxReviewService` | Approval gate of automatic mode (ADR-015): collects finished downloads, and once the inbox has been quiet for 30 s prepares one inbox plan and keeps it in `PlanRegistry` for the Organize tab. Its summary and the files it covered are stored, so after a restart the plan is still offered and unchanged files are not planned again. Retries a failed plan after 10 minutes. The scheduled task "Plan the inbox" (`InboxPlanTask`, no default schedule) prepares one on demand. Has no way to move a file | `OrganizationPlanner`, `PlanRegistry`, `IFileProbe` |
| `LibraryItemAddedListener` / `LibraryReviewService` | In-library model, off by default (`EnableLibraryItemPlanning`): the listener subscribes to `ILibraryManager.ItemAdded` and never throws; the service keeps added films and episodes under a Movies, TV or Anime root and, once none has arrived for 60 s, prepares one plan per root for only those files (`PlanConfiguredRootItemsAsync`) and keeps it in `PlanRegistry`. A plan with nothing to do does not replace one that still waits. Has no way to move a file | `ILibraryManager`, `OrganizationPlanner`, `PlanRegistry` |
| `FileStabilityMonitor` | Decides whether an inbox file has finished arriving (signals 1–5 below); reads only, never changes a file | `IFileProbe` (`FileSystemFileProbe`), `TimeProvider`, configuration |
| `JobQueue<T>` *(planned)* | Bounded channels, per-key locks, retry | `System.Threading.Channels`, Polly |
| `ProviderHealthMonitor` | Last success/error, quota state | Adapters |
| `ImdbDatasetImporter`, `ImdbDatasetTask` | Download IMDb's official `title.ratings.tsv.gz` at most once a day when the setting is on, validate it, and hand it to the store; the scheduled task "Update IMDb ratings" runs daily at 04:00 | `IHttpClientFactory`, `ImdbRatingsReader`, `IImdbRatingStore` (`SqliteImdbRatingStore`) |
| `ImdbDatasetRatingAdapter` | IMDb rating and votes from the stored file; preferred over OMDb's copy of the IMDb rating | `IImdbRatingStore` |
| Stores | Journal, plans, identification results, overrides, provenance, ratings, cache | SQLite (`SqliteProviderCache`, `SqliteEnrichmentStore` since Phase 4) |

---

## 4. Metadata aggregation

```
Jellyfin refresh ─► JumpStartMovieProvider.GetMetadata(MovieInfo)
                       │
                       ▼
     1. Build MediaQuery (name, year, path, ProviderIds, language)
     2. Resolve identity (TMDB is the identity provider):
          TMDB ID present ─► verified by fetching its details ─► confidence 100
          else IMDb/TVDB ID ─► TMDB find ─► confidence 100
          else ─► search ─► MediaIdentificationEngine ranks the candidates
          seasons/episodes ─► inherit the series ID; need season/episode numbers
     3. Below the configured confidence (default 80) ─► return no result;
        store the IdentificationOutcome (candidates + scores) for review
     4. Fetch details from every other enabled adapter (rate-limited, cached);
        an unavailable adapter is skipped, never fatal
     5. Normalize ─► ProviderRecord per adapter
     6. FieldMerger: for each field, walk FieldPriorityPolicy order; take the first
        value that passes validation (non-empty, language match, date within
        ±1 year of the identified year)
     7. Ratings: collect from rating adapters not already asked, compute the
        Unified Score, select CommunityRating and CriticRating
     8. Store provenance (field ─► provider, value hash, fetched_at) and ratings
     9. Return MetadataResult<Movie>; Jellyfin merges it, honouring locked fields
```

### Conflict resolution rules (in order)

1. A locked field or manual override always wins and is never proposed for change.
2. The configured provider priority for that field.
3. Skip values that fail validation (for example a year more than 1 away from the identified release year, empty strings, overviews in the wrong language when a correct-language one exists).
4. For lists (genres, studios): the primary provider's list, de-duplicated case-insensitively. No unions across providers by default, because unions produce noisy genre lists. A union is available as an option.
5. For people: the highest-priority provider that has any cast, merged with crew from the same provider. Cross-provider person matching is by external ID only.
6. With "Preserve existing metadata" on (the default), a refresh Jellyfin starts by itself never changes a field that already has a value; ratings still update. An administrator's "Refresh metadata" counts as the approval to replace values. Details in [JELLYFIN_INTEGRATION §3](JELLYFIN_INTEGRATION.md#locked-fields-and-manual-edits). *(Planned with the dashboard in Phase 9: a metadata history that logs every change versus the item's current value.)*

---

## 5. Smart matching

### Signals

| Signal | Source | Weight / effect |
|---|---|---|
| External ID (IMDb `tt…`, TMDB, TVDB) from Jellyfin item, NFO, or `[tmdbid-123]` / `{imdb-tt…}` tags in the path | Item, NFO, path | Verified ID ⇒ score 100 (Exact); unverified ID still contributes 60 |
| Title similarity | Parsed name vs. title, original title, alternative/localized titles | 0–45 (normalized token-set similarity; diacritics and punctuation folded) |
| Year | Parsed year vs. release/first-air year | exact +25 · ±1 +12 · absent 0 · mismatch −30 |
| Kind agreement | `SxxEyy` pattern / folder layout vs. candidate type | +10 / −40 if contradictory |
| Runtime | Probed duration vs. provider runtime | within 5% +10 · within 15% +5 · beyond 30% −10 |
| Episode check | Season/episode exists for the candidate series | +10 / −25 |
| Air date | Date-named episodes vs. episode air date | exact +15 |
| Uniqueness | Gap between top and second candidate | top − second < 10 ⇒ −15 (ambiguous) |

*As built (2026-12-18):* external ID, title, year, kind, episode check, runtime, air date and uniqueness are applied (`Matching/MatchScorer.cs`). Title similarity compares the parsed name with the title in the configured language and the original title of every search result. When the search alone stays under the confidence threshold, the three best movie or series candidates are also compared by their other titles from TMDB (`alternative_titles`: regional, translated and former titles, at most 50 per item), and the best of all these comparisons counts, so the other titles can only raise a candidate's title score. They are used only to identify a file and are never written to Jellyfin. The episode check runs when a series is looked up for an episode file: the three best candidates are asked for the file's season and episode, and a candidate without it loses 25 points, so two series with the same title (for example *The Office* UK and US) are told apart by the episode. The runtime check runs only when the organizer plans a movie file (not a cd1/cd2 part) and the search alone stays under the confidence threshold: the file's playing time is read through Jellyfin's media encoder (`Jellyfin/JellyfinMediaLengthReader.cs`) and compared with the three best candidates' runtimes (+10 within 5%, +5 within 15%, −10 beyond 30%). A file whose length cannot be read gets no runtime signal. An episode named by date is looked up by its air date (`Core/Interfaces/IEpisodeDateLookup.cs`, implemented by `Providers/Tmdb/TmdbAdapter.cs`): the series candidates are checked for exactly one episode that first aired that day (the same +10/−25 as the episode check), and the season and episode number of that episode are used for the episode lookup and the planned file name. In Jellyfin's own metadata refresh, a date-named episode is looked up the same way, but its season and episode number are left empty because Jellyfin clears them for such files on every scan.

The score is clamped to 0–100 and mapped to the bands in the PRD (Exact ≥ 95, High 80–94, Medium 60–79, Review < 60). Weights live in one table, are covered by unit tests, and are tuned against a labeled fixture corpus checked into `tests/fixtures/identification/`.

Same-title remakes (for example *Dune* 1984 vs. 2021) are resolved by year. With no year and two strong candidates, the uniqueness penalty forces manual review.

Filename parsing uses Jellyfin's own `Emby.Naming` (`VideoResolver`, `EpisodePathParser`, `CleanDateTimeParser`, `StackResolver`, `ExtraRuleResolver`) so that Jump Start and Jellyfin interpret names identically. Release-group noise (resolution, codec, source tags) is extracted into `MediaProperties` for the `Resolution`, `Codec`, `Source`, `Edition` template tokens.

---

## 6. File scanner and classification

### Scanner (read-only)

- Inputs: configured roots (movies, TV, anime, specials, extras, inbox).
- Uses `Directory.EnumerateFiles` with `EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = Hidden | System, IgnoreInaccessible = true }` and does **not** follow symbolic links or junctions into other trees.
- Emits `ScannedFile` records: path, size, mtime, kind (video, subtitle, artwork, nfo, chapter, other), and parse result.
- Groups videos with candidate sidecars by basename stem and folder.
- Compliance checks compare the current path with the path the template would generate: compliant, non-compliant, or unknown (not identified).
- Detects orphan sidecars (no video with a matching stem). Duplicate candidates (same external ID, multiple files that are not stacked parts or editions) are found by `OrganizationPlanner` after identification, within one plan and against the destination folder; see FILE_ORGANIZATION §4.
- Incremental: stores the last scan's `(path, size, mtime)` and re-parses only changed entries.

### Classification

| Class | Rule (first match wins) |
|---|---|
| Extra / trailer / behind-the-scenes | `Emby.Naming` extra rules (suffixes like `-trailer`, folders like `extras/`, `behind the scenes/`) |
| Episode | Episode pattern (`S01E02`, `1x02`, date-based) or inside a series/season folder |
| Special | Season 0 / `Specials` folder / provider marks it special |
| Anime | Inside the Anime root. As built for the inbox: TMDB lists the film, or the episode's series, under Animation and its original language is Japanese (`AnimeRule`); such an item is planned into the Anime root when one is set. The AniList rule is not built |
| Multi-part movie | `StackResolver` (`cd1`, `part2`, …) |
| Movie version | Same identified movie, different resolution or edition |
| Movie | Default for an identified feature without episode signals |
| Unknown | No class reaches the confidence threshold → manual review |

A file is **never** classified as a movie merely because it is a video.

---

## 7. Execution modes: one pipeline

```
           Manual (dashboard)                Automatic
           ─────────────────                ──────────
   "Scan" / "Preview" button        Inbox watcher / ItemAdded / schedule
                 │                                 │
                 └──────────────┬──────────────────┘
                                ▼
          OrganizePipeline.PlanAsync(scope)     ← read-only
          scan → identify → classify → template → collision check → plan
                                ▼
                      Plan stored (Pending)
                                ▼
         Approval gate ── a person approves items on the Organize tab,
                          in both modes (ADR-015). Automatic mode only
                          prepares the plan and waits.
                                ▼
          OrganizePipeline.ExecuteAsync(plan)   ← SafeFileOperationService
                                ▼
                LibrarySynchronizer ─► journal Completed
```

*(Both branches exist. `PlanRegistry` holds the newest 16 plans in memory and in SQLite (`organization_plans`), so they survive a restart. The automatic branch ends at the plan: `InboxReviewService` prepares it after finished downloads, `LibraryReviewService` after Jellyfin adds a film to a library root (off by default), and the Organize tab shows each with a button that opens it.)*

Manual and automatic modes differ only in who makes the plan. A person always passes the approval gate, and there is no second code path.

**Dry run is mandatory before the first execution:** a scope (root folder) cannot execute until at least one preview has been generated for it, and the global "Dry run" switch is on by default. *(As built: every execution names an item of a generated plan for that root and carries an explicit approval, so no root executes without a preview; nothing separately remembers reviewed previews. See FILE_OPERATION_SAFETY §3.)*

### Automatic mode details

- **Inbox model (recommended):** the user configures inbox folders outside the libraries. Files are organized into the library roots, so Jellyfin sees them only at their final path. Moving from the inbox into a library root is implemented (ADR-014, [FILE_ORGANIZATION.md §1](FILE_ORGANIZATION.md#inbox-routing)); watching the inbox is planned.
- **In-library model:** with `EnableLibraryItemPlanning` on (off by default), `LibraryItemAddedListener` passes each film or episode Jellyfin adds under a Movies, TV or Anime root to `LibraryReviewService`. Once no item has arrived for 60 s it prepares one plan per root that covers only the added files and keeps it for the Organize tab. Like the inbox model it only plans; every move waits for approval (ADR-015).
- **File stability** (all must pass before planning):
  1. size and mtime unchanged across N consecutive checks (default 3 checks, 20 s apart);
  2. settle delay since last change (default 60 s);
  3. minimum size (default 50 MB for video; configurable);
  4. the file can be opened with `FileShare.None` (Windows) or with read access plus no recent writes (Linux/macOS, where advisory locks are not reliable);
  5. no partial-download markers: siblings or extensions like `.part`, `.!qB`, `.crdownload`, `.tmp`, `_UNPACK_`/`_FAILED_` folders;
  6. optional external completion signal (a `.jumpstart-ready` marker or an API call from a downloader script) *(planned)*.
- Failed stability checks are retried with exponential backoff up to a limit, then reported *(planned, part of the watcher and queue)*.
- **As implemented** (`MediaOrganizer/Automation/FileStabilityMonitor.cs`): signals 1–5. Checks closer together than the interval do not count. Any change of size or modification time, or a partial-download marker, starts the count again. The settle delay runs from the later of the first sighting of the current size and time and the file's modification time; a modification time in the future is ignored. The size limit is judged only once the file is otherwise stable, and the open test runs last. Settings are read on every check. The marker rules are shared with the scanner (`Scanner/IncompleteDownloadMarkers.cs`). A download that has no marker and no open handle and pauses for longer than the checks plus the settle delay looks finished; `InboxSoakTests` covers the supported cases.

---

## 8. Background processing

> Planned, except that provider requests are rate-limited per provider and limited in flight across all providers (`MaxConcurrentProviderRequests`, read on every request; a retry's backoff does not hold a slot), the executor runs one operation at a time, and the inbox has its own queue (`InboxWorkChannel`: bounded at 1,000, de-duplicated, one worker; a path offered while it is being checked is queued again when that check ends; a full queue drops the path and the next scan finds it again, so event handlers never wait). The other queues do not exist yet.

| Queue | Default concurrency | Notes |
|---|---|---|
| Metadata enrichment | 4 | Bounded further by each provider's rate limiter |
| Scanning | 1 | One scan per root at a time |
| Identification | 4 | |
| Rename + Move | 2 | Never two operations on the same file or destination folder |
| Sidecars | part of Rename + Move | Same operation, same lock |
| Artwork | 2 | |
| Library sync | 1 | Coalesces paths in the same folder |

- `System.Threading.Channels` bounded channels; producers wait when full (no unbounded memory growth).
- **Keyed locks** by normalized source path, destination path and Jellyfin item ID prevent conflicting concurrent work.
- **De-duplication:** a job whose key is already queued or running is dropped and logged.
- **Retries:** Polly (the server's own 8.7.0 copy) with exponential backoff and jitter for transient HTTP and IO errors. Permanent errors (401, 404, invalid template) are not retried.
- **Timeouts:** 30 s per HTTP request, overall budget per job.
- Every job takes a `CancellationToken` linked to server shutdown.
- Work runs on background tasks only. Event handlers and controller actions return immediately after enqueueing.

---

## 9. Storage

**Decision:** one SQLite database at `<plugin data folder>/jumpstart.db`, opened through `Microsoft.Data.Sqlite`, which the Jellyfin server already ships (10.0.11 in 12.0, 10.0.14 in 12.4; Jump Start compiles against 10.0.11). The plugin compiles against it with `ExcludeAssets=runtime`, so no second SQLite copy is loaded *(spike S4)*. Plugin settings stay in Jellyfin's standard plugin XML configuration.

Why SQLite and not JSON files: the operation journal needs atomic, durable state transitions and queries ("all operations in state Executing"). JSON files would mean re-implementing transactions. Why not EF Core: unnecessary weight; a handful of tables with hand-written SQL is simpler to review.

| Table | Purpose |
|---|---|
| `schema_version` | Single row; current migration number |
| `operations` ✅ | Journal: operation_id, root_path, destination_root_path (NULL = same as root_path), user_data_restore_path (NULL = no watch-data restore owed), state, error, timestamps |
| `operation_steps` ✅ | Ordered steps per operation with paths, fingerprint and their own state (write-ahead intents) |
| `operation_user_data` ✅ | Per-user watch data captured before a move |
| `organization_plans` ✅ | The newest 16 plans (id, created_at, the whole plan as JSON). A row a later build cannot read is dropped |
| `organizer_review_state` ✅ | What automatic mode knows about its newest prepared plans, as JSON under `inbox` and `library` |
| `identifications` ✅ | Last identification per lookup: kind, query title/year, matched, subject, confidence, candidates (JSON) |
| `manual_overrides` | User-pinned matches and per-field metadata overrides |
| `provenance` ✅ | subject, field, provider, value hash, fetched_at |
| `ratings` ✅ | subject, source, provider, score, max, votes, url, updated_at |
| `imdb_ratings_0`, `imdb_ratings_1` ✅ | Two slots for IMDb's ratings file: title_id, rating, votes. An import fills the slot not in use in batches of 20,000 rows, so other writers wait at most one batch |
| `imdb_dataset_state` ✅ | One row: active slot, imported_at, title_count. Written in one short transaction after the last row, so readers never see a half-imported file; no row means no file was imported |
| `provider_cache` ✅ | provider, key, payload, size, expires_at, last_access |
| `metadata_history` | item_id, field, old/new hash, source, timestamp |
| `scan_index` | path, size, mtime, last parse result |

✅ = exists. Migrations: 1 metadata tables (Phase 4), 2 operation journal, 3 `operation_user_data` (Phase 6), 4 `operations.destination_root_path` (Phase 8), 5 the IMDb ratings file (two slots of about 45 MB each for 1.6 million titles), 6 `operations.user_data_restore_path` (watch data still to restore after a crash), 7 `organization_plans` and `organizer_review_state` (plans kept across a restart). The other tables are planned. Metadata tables are keyed by a **subject key** derived from provider IDs (`movie:tmdb:603`, `series:tmdb:1399`, `season:tmdb:1399:1`, `episode:tmdb:1399:1:1`) rather than a Jellyfin item ID: the data belongs to the title, so it survives a library rescan that assigns new item IDs, and Jellyfin's `GetMetadata` call does not provide an item ID.

- `PRAGMA journal_mode=WAL; synchronous=FULL` for the journal; every state transition is one transaction.
- Forward-only numbered migrations in code; before each migration the DB file is copied to `jumpstart.db.bak-<version>`.
- Indexes on `operations(state)`, `operations(item_id)`, `ratings(item_id)`, `cache(expires_at)`, `plan_items(plan_id, status)`.
- Startup integrity check (`PRAGMA quick_check`); on failure the DB is moved aside and rebuilt. The cache is disposable; the journal is restored from the latest backup and reconciled against the filesystem by `RecoveryService`.
- Retention: completed operations kept 365 days (configurable); cache bounded by size.

---

## 10. Security risk assessment

| # | Threat | Impact | Likelihood | Mitigation |
|---|---|---|---|---|
| T1 | Path traversal via template tokens (`../`, absolute paths in a title) | Files written outside library | Medium | Tokens sanitized **before** substitution; rendered path canonicalized and checked to be under the configured root; separators in token values replaced |
| T2 | Symlink/junction escape | Move outside roots, overwrite system files | Medium | Resolve every existing ancestor with `ResolveLinkTarget(returnFinalTarget: true)`; refuse if any resolves outside the root; symlinked media files skipped by default |
| T3 | Overwriting existing files | Data loss | Medium | Never `overwrite: true`; temp file created with `FileMode.CreateNew`; final step re-checks destination under lock |
| T4 | API key leak via logs, API responses, exports | Credential misuse | Medium | Keys kept out of `PluginConfiguration` (ADR-013); write-only API that returns only configured/not-configured; tests assert values never appear in logs or responses; planned for Phase 4: `SecretString` type with redacted `ToString`, HTTP logging that excludes query strings for key-in-URL providers (OMDb) |
| T5 | API keys readable from `secrets.json` on disk | Credential misuse by local users | Medium | Keys are outside the configuration XML (ADR-013); the file is mode 0600 on Unix and inherits the data folder's permissions on Windows; no encryption at rest (ADR-016); no claim of secure storage |
| T6 | SSRF via provider-returned image URLs | Requests to internal network | Low–Medium | HTTPS only; host allow-list per adapter (`image.tmdb.org`, `assets.fanart.tv`, `artworks.thetvdb.com`, `s4.anilist.co`, OMDb poster host); provider base URLs are constants, not settings |
| T7 | Non-admin users calling organizer APIs | Unauthorized file moves | Medium | Every controller requires `Policies.RequiresElevation`; mutating endpoints require POST plus confirmation token from a preview |
| T8 | CSRF / XSS in dashboard | Admin session abuse | Low | Jellyfin token auth headers (not cookies) for API calls; all dynamic text inserted with `textContent`, never `innerHTML` |
| T9 | Malicious NFO / filenames (XML bombs, huge files) | DoS | Low | `XmlReaderSettings { DtdProcessing = Prohibit, MaxCharactersInDocument }`; size caps |
| T10 | Partial-download processing | Corrupt library entries | Medium | Multi-signal stability checks (§7) |
| T11 | Crash mid-move | Lost or duplicated files | Medium | Write-ahead journal, source preserved until verification, `RecoveryService` |
| T12 | Supply-chain (dependencies, Actions) | Compromised build | Low–Medium | Minimal dependencies; Dependabot; dependency-review; Actions pinned to commit SHAs; least-privilege `permissions:` |
| T13 | Provider ToS violation | Key revocation / legal | Low | User-supplied keys, no scraping, attribution page, rate limiting |

---

## 11. Architecture decision records

| ADR | Decision | Consequence |
|---|---|---|
| 001 | Target Jellyfin **12.x / net10.0**; compile against 12.0.0, `targetAbi 12.0.0.0` | 10.11 users are not supported; CI also checks latest 12.x |
| 002 | **One aggregating provider per item type**, field-level merge inside the plugin | Admin must order "Jump Start" first; Jellyfin's merge only fills gaps |
| 003 | Multi-provider ratings in plugin store; Jellyfin's two rating fields filled by configurable choice | Full ratings visible only in Jump Start dashboard/API |
| 004 | **SQLite** via server-provided `Microsoft.Data.Sqlite`; settings in plugin XML | Small, transactional, no extra runtime dependency |
| 005 | **Single assembly** with architecture tests instead of multiple projects | Simple packaging; boundaries still enforced |
| 006 | Reuse **Emby.Naming** parsers | Identification consistent with Jellyfin |
| 007 | **Inbox model** preferred for automatic mode; in-library supported | Fewer duplicate/rediscovery issues |
| 008 | **No path mutation of Jellyfin items**; sync via `ILibraryMonitor` targeted refresh | Live S5/S6 passed on Jellyfin 12.4 for an item with a shared TMDb ID; for items without one, Jump Start snapshots and restores watch data itself (not checked live yet) |
| 009 | Cross-volume: copy → verify SHA-256 → finalize; **source kept by default** | Safe by default; user opts in to source removal, which runs only after every step is verified and both copies pass verification again; rollback then copies the file back |
| 010 | User-supplied API keys; no bundled keys | Extra setup step; no shared-key leakage or ToS breach |
| 011 | Dashboard = embedded HTML/JS with Jellyfin's own components and CSS variables; no front-end build chain in 1.0 | Fewer dependencies; consistent look |
| 012 | License **GPL-3.0-or-later**, copyright Ajie Wibowo *(confirmed by owner 2026-12-07)* | Matches the official template and most Jellyfin plugins |
| 013 | **Credentials live in a separate secret store** (`secrets.json`, mode 0600 on Unix), never in `PluginConfiguration` | Jellyfin's standard `/Plugins/{id}/Configuration` endpoint returns the whole configuration object to the browser, so anything in it would be exposed to the dashboard. Credentials are set and removed through write-only `/JumpStart/Secrets/{kind}` endpoints |
| 015 | **Automatic mode only plans; a person approves every move** *(owner, 2026-12-18)*. A finished download is planned, and the plan waits on the Organize tab. This replaces the earlier design in which a policy approved high-confidence items | `EnableAutomaticRenameMove`, `MinimumConfidence` for automatic execution and `RequireApproval` have no effect in automatic mode; nothing moves while nobody is watching |
| 014 | **Inbox items move into the Movies or TV root** *(owner, 2026-12-18)*. One operation has a source root and a destination root (`OperationRoots`), and they may differ only for an inbox item | Organized files leave the inbox, so Jellyfin sees each file once. The inbox and the library roots must not overlap |
| 016 | **Credentials are not encrypted at rest.** ASP.NET Core Data Protection was considered *(2026-12-18)*. Its key ring would sit on the same disk, readable by the same account, so it would not stop anyone who can read `secrets.json`. Where the server keeps no persistent key ring (for example a container without a writable home folder) the keys change on every restart, and every stored credential would become unreadable | Keys stay plain text in `secrets.json` with owner-only file permissions; the dashboard and documentation say so plainly. Protecting them is the job of the server's account and disk permissions |

---

## 12. Source layout

Folders that exist today. Planned work adds `MediaOrganizer/Automation/` and more provider folders.

```
JumpStart/
├── .github/                      CI workflow, Dependabot
├── branding/                     logo, icons, social preview
├── docs/                         this documentation
├── scripts/                      version check, dev server, branding build
├── src/JumpStart/
│   ├── Plugin.cs
│   ├── ServiceRegistrator.cs     all dependency injection
│   ├── Configuration/            PluginConfiguration, configPage.html (embedded)
│   ├── Core/                     Models, Interfaces, Enums (no Jellyfin refs)
│   ├── Aggregation/              MetadataAggregationEngine, FieldMerger, priorities
│   ├── Ratings/                  UnifiedScoreCalculator, RatingSelector
│   ├── Matching/                 MediaIdentificationEngine, MatchScorer, TitleSimilarity
│   ├── Providers/Http/           ProviderHttpClient (cache, rate limit, retries), ArtworkDownloader
│   ├── Providers/{Tmdb,Omdb}/    provider adapters
│   ├── Health/                   PluginHealth, ProviderHealthMonitor
│   ├── Jellyfin/                 Jellyfin metadata and image providers, mapping
│   ├── MediaOrganizer/
│   │   └── Scanner/  Parsing/  Classification/  NamingTemplates/  Planning/
│   ├── FileOperations/           SafeFileOperationService, PathValidator, CollisionDetector,
│   │                             PlanRegistry, file gateway, Jellyfin library synchronizer
│   ├── BackgroundJobs/           startup, operation recovery, library-sync retry
│   ├── Storage/                  database, migrations, journal, cache, secret store
│   └── Api/                      REST controllers (admin only)
├── tests/
│   ├── JumpStart.Tests/          unit, architecture and filesystem tests (temp dirs)
│   └── fixtures/                 synthetic provider responses
├── Directory.Build.props         version, analyzers, nullable, warnings-as-errors
├── build.yaml                    plugin metadata (jprm-compatible)
├── JumpStart.slnx
└── AGENTS.md, CLAUDE.md, README.md, CHANGELOG.md, DEVELOPMENT_STATUS.md, LICENSE
```

`Dashboard/` from the master brief's sample layout is split into `Configuration/` (embedded pages) and `Api/` (controllers), which matches how Jellyfin plugins ship web pages.
