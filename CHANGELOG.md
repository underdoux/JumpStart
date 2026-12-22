# Changelog

All notable changes to Jump Start are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.2] - 2026-12-22

Third pre-release. It fixes the known issues of the Organize tab and removes two settings that did nothing.

### Removed

- The **Require approval** and **Automatic rename + move** settings. Neither did anything: every move already waits for your approval on the Organize tab, and automatic mode only prepares plans. Saved settings load as before.

### Fixed

- A film you have moved no longer shows in its plan when you open the plan again; only the items still to do are listed.
- Moving a file, or undoing a move, no longer keeps the page waiting up to two minutes while Jellyfin finds the file. The answer comes after a few seconds; the watch data follows by itself, and History shows when it is done.
- A plan prepared for your approval on the Organize tab is no longer lost when Jellyfin restarts. Automatic mode also does not plan an unchanged inbox file again after a restart.

## [0.1.1] - 2026-12-18

Second pre-release. It adds the providers' logos to the credits; nothing else changes.

### Added

- TMDB's logo next to its notice under Data sources and credits on the Settings tab, as TMDB's terms ask.
- IMDb's and Trakt's logos next to their notices under Data sources and credits.

## [0.1.0] - 2026-12-18

First pre-release, for trying out. Every feature has automatic tests, but it has not yet been tried on a real library with real provider keys. Dry run is on and nothing moves without an administrator's approval.

### Added

- A **Data sources and credits** section on the Settings tab names every provider Jump Start uses, with the notices their terms ask for, including IMDb's "Information courtesy of IMDb".
- Anime in the inbox now goes to your Anime folder when you have set one. Jump Start counts a film or series as anime when TMDB lists it as animation in Japanese. Without an Anime folder, anime goes to the TV or Movies folder as before.
- Jump Start asks before it saves settings that let it move files for real (Dry run turned off) or delete originals after a move to another drive. Cancel keeps the saved settings as they were.
- Films and series named by another of their titles, such as a regional, translated or former title, are now recognized. When Jump Start is unsure about a file, it also compares the file name with the other titles TMDB lists for the best few matches.
- The Ratings tab shows which fields Jellyfin keeps locked on an item. Where a field is locked, the list of field sources says that Jellyfin kept your value and not the provider's, so the list no longer suggests that a locked field was changed.
- **Choose match** on the Organize tab. When Jump Start is not sure which movie or series a file is, or picked the wrong one, open the file's details, search TMDB by title and year, and choose the right match, or enter its TMDB ID. Jump Start plans that file again with your choice and shows where it would go; nothing moves until you approve it as usual. Files Jump Start cannot recognize as a movie or an episode still need a clearer name. New API: `GET /JumpStart/Organization/Plans/{id}/Candidates` and `POST /JumpStart/Organization/Plans/{id}/Match`.
- A release package and plugin repository for Jellyfin. Each release will be installable by adding the Jump Start repository address under Repositories in Jellyfin's plugin settings.
- **Fetch missing images** in the metadata quality check on the Ratings tab. After you confirm, Jellyfin is asked for the posters, backdrops and logos that items lack, at most 200 items each time. Images that are already there and all other metadata stay as they are, and no media file moves.
- Duplicate warnings when you organize. If two files in a plan are the same movie or episode in the same quality, or the destination folder already has the same video as another file type, both are marked for review and their details on the Organize tab list the other file. Nothing is merged or deleted; you choose which one to move.
- A metadata quality check on the Ratings tab. **Check the library** scores each movie, series and episode from 0 to 100 and lists the least complete first with what is missing, such as a plot summary, a poster or a TMDB ID. It only reads; refresh an item's metadata to fill the gaps.
- TheTVDB for series and episodes. Store your TheTVDB API key (and your subscriber PIN, if your key needs one) under Provider credentials, and Jump Start adds TheTVDB's titles, summaries, air dates and runtimes after TMDB; episode titles and air dates prefer TheTVDB. Titles and summaries are used only in your library's language. "Use TheTVDB" is on by default and does nothing without a key; turning it off deletes its stored answers.
- Extra images from Fanart.tv for movies and series: posters, backgrounds, logos, banners, thumbnails, clear art and disc images. Store a free Fanart.tv API key under Provider credentials (a personal key is optional) and they appear next to TMDB's images when you choose images for an item. Series need a TheTVDB ID, which TMDB usually provides. "Use Fanart.tv images" is on by default and does nothing without a key; turning it off deletes its stored answers.
- AniList scores for anime. Turn on "Use AniList for anime" (off by default; no key needed) and Japanese, Chinese and Korean animated movies and series get their AniList score, with the number of scores and a link to AniList. Jump Start uses a score only when exactly one AniList entry of the same kind has the title's original or translated name and started within a year of it, so a doubtful match gives no score rather than a wrong one. Turning AniList off deletes its stored answers.
- Trakt community ratings for movies, series and episodes, with the number of votes and a link to the Trakt page. Turn on "Use Trakt" (on by default) and store a free Trakt client ID under Provider credentials; no Trakt sign-in is needed. The Trakt rating counts in the Unified Score and can be chosen as the community rating. Turning Trakt off deletes its stored answers.
- The setting "After moving to another drive" can now remove the original file (off by default). When you choose "Remove the original after the copy is verified", Jump Start deletes the original only after every file of the item was copied and checked, and after checking both copies once more. If a check fails, the original is kept and the move still completes. Undo copies the file back to its original place before it removes the new copy.
- "Preserve existing metadata" now works (it is on by default). When Jellyfin refreshes an item by itself, in a library scan, the scheduled refresh or Identify, Jump Start no longer changes a title, summary, date, genre or other field that already has a value, and keeps the cast it already has. Ratings still update. "Refresh metadata" from an item's menu still uses Jump Start's values.
- Episodes named by date, such as `The.Daily.Show.2021.01.04.mkv`, are identified by the day they aired. Jump Start looks for the one episode TMDB lists for that day and uses its season and episode number in the new file name. When no episode, or two, aired that day, the file waits for review.
- When the search alone is not sure which movie a file is, Jump Start compares the file's playing time with each candidate's runtime on TMDB. Two movies with the same title, such as the two films called Dune, are told apart by their length. Parts of a stacked movie (cd1, cd2) are not compared, because each part is shorter than the movie.
- When Jump Start identifies the series of an episode file, it checks that the series has that season and episode. Two series with the same name, such as The Office (UK) and The Office (US), are now told apart, and a series without the episode goes to review.
- Refreshing an item from the dashboard now fetches fresh data from TMDB and OMDb instead of the stored copy. Seasons and episodes of a series that has ended are kept 30 days instead of 3, and the stored data of a provider you turn off is deleted.
- Watched status now survives a crash during a move or an undo: after Jellyfin restarts and finds the file, each user's watch history is restored where the video now is. This includes what was watched after the move and before an undo.
- The setting "Maximum concurrent provider requests" now works: Jump Start keeps at most that many requests to TMDB, OMDb and other providers in flight at once (default 4). A change takes effect without a restart.
- New setting "Plan new library items" (off by default): when Jellyfin adds a film or episode to the Movies, TV or Anime folder, Jump Start prepares a plan for it and shows it on the Organize tab with a button to open it. Nothing moves until you approve it there. New API: `GET /JumpStart/Organization/Library/Review`.
- New Ratings tab on the dashboard: search your libraries by name and open a movie, series, season or episode to see every rating Jump Start stored (with votes and the provider it came from), the Unified Score, and which provider each field came from. New API: `GET /JumpStart/Items?search=`.
- New Maintenance tab on the dashboard: it shows the state and size of Jump Start's database and how many provider answers are cached, per provider. **Clear cached provider data** asks for confirmation, then removes only the cache, so the next refresh asks TMDB, OMDb and the others again. Identified titles, ratings, the move history and media files are not touched. New API: `GET /JumpStart/Maintenance`, `POST /JumpStart/Maintenance/ProviderCache/Clear?approved=true`.
- The Organize tab lists the inbox queue: files that are still arriving, with the time of the next check, and finished downloads that wait to be planned. It refreshes every 30 seconds while the tab is open and never moves a file. `GET /JumpStart/Organization/Inbox/Review` now also returns `ArrivingFiles`, `Arriving` and `Waiting`.
- Automatic mode prepares a plan for finished downloads in the inbox and shows it on the Organize tab ("Show this plan"). It never moves a file: every move still needs your approval there. New API: `GET /JumpStart/Organization/Inbox/Review`, `GET /JumpStart/Organization/Plans/{planId}`.
- Plugin foundation for Jellyfin 12.x (`net10.0`, `targetAbi 12.0.0.0`) with permanent plugin GUID `869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2`.
- Configuration with safe defaults: dry run on, approval required, automatic organization off, minimum confidence 95, cross-volume sources kept.
- Dashboard page with status, safety settings and write-only provider credential fields.
- Administrator-only API: `GET /JumpStart/Health`, `GET /JumpStart/Secrets`, `PUT|DELETE /JumpStart/Secrets/{kind}`.
- SQLite storage with integrity check, quarantine of corrupt files, pre-migration backup and forward-only migrations.
- Credential store kept separate from the plugin configuration.
- CI workflow (build, tests, format check, compatibility build against the latest Jellyfin 12.x) and Dependabot configuration.
- Brand identity: logo, icon, favicon and social preview in `branding/`, generated by `scripts/branding/build-assets.mjs`; brand guidelines in `docs/BRAND_GUIDELINES.md`; logo in the README and the dashboard page header.
- Metadata engine: "Jump Start" metadata providers for movies, series, seasons and episodes, plus an image provider, backed by TMDB (identity, details, cast, artwork) and OMDb (IMDb, Rotten Tomatoes and Metacritic ratings).
- Field-level merge with configurable provider priority per field and stored provenance.
- Confidence-scored identification with a configurable threshold (default 80); low-confidence matches are not applied.
- Unified Score and configurable sources for Jellyfin's community and critic ratings.
- Provider cache with size limit, per-provider rate limiting, retries and health tracking; API keys never appear in logs.
- Administrator-only API: `GET /JumpStart/Providers`, `POST /JumpStart/Providers/{source}/Test`, `GET /JumpStart/Items/{itemId}/Ratings`.
- Dashboard sections for metadata settings and provider connection tests.
- Read-only organizer: media scanner, filename/folder parsing, classification, and a destination planner for movies, series, episodes and anime (Phase 5).
- Safe Rename + Move executor: explicit-approval execution, SQLite write-ahead operation journal, same-volume moves, verified cross-volume copies that retain the source, SHA-256 verification, reverse-order rollback, and destination permission/space preflight (Phase 6, in progress).
- Startup recovery audit that reconciles interrupted moves only when size, modification time and SHA-256 prove the outcome, marking everything else `NeedsAttention` without touching files.
- Jellyfin library synchronization after moves: targeted refresh through `ILibraryMonitor`, `ReattachUserDataAsync` for watched state, and a background retry service for `SyncPending` operations.
- Operation history API: `GET /JumpStart/Operations` (recent operations, newest first) and `GET /JumpStart/Operations/{id}` (detail with ordered steps), administrator-only.
- Manual rollback of a finished operation: `POST /JumpStart/Operations/{id}/Rollback?approved=true` moves verified files back to their original paths, removes folders it created, and never overwrites an occupied original path.
- Crash-safe rollbacks: the rollback intent (`RollingBack` state) and each step's start are journaled before any file moves, startup recovery reconciles an interrupted rollback from fingerprints without touching ambiguous files, and a repeated approved call finishes the restore.
- Organization API: `POST /JumpStart/Organization/{rootKind}/Plan` generates a read-only plan for a configured root, and `POST /JumpStart/Organization/Execute?planId=&sourcePath=&approved=true` executes one approved item through the journaled executor.
- Sidecars (Phase 7): folder-level artwork attaches to the folder's single video and keeps its own name at the destination, `<stem>.trickplay/` folders are skipped with a clear reason, and videos, subtitles, NFO files and artwork all move in one journaled, rollback-safe operation.
- Crash-matrix hardening (Phase 6): folder-creation intent is journaled before a folder is made and plans carry one folder step per missing level, so rollback and recovery remove exactly the empty folders Jump Start created; a failed execution's rollback is journaled as `RollingBack` and survives a crash; a retained cross-volume copy is deleted rather than moved back on rollback; startup recovery removes Jump Start's own unpublished staging copy when the source is proven intact and finishes an interrupted rollback whose files are all proven restored.
- Watched state survives a move even when Jellyfin has no shared provider ID: every user's watch data (played, play count, resume position, favorite, rating, last played) is journaled before the move (database migration 3) and merged into the rediscovered item afterwards without removing newer data; a move stops before touching files if that data cannot be read, and a rollback carries the data back.
- Design notes: `docs/WATCHED_STATE_CONTINUITY.md` (watched-state options and the implemented choice) and `docs/DASHBOARD_ORGANIZER_PLAN.md` (plan review, approval and history/rollback screens).

- Inbox to library: files planned from the inbox root move into the Movies or TV root, with the source confined to the inbox and the destination to the library root. Rollback returns them to the inbox. Database migration 4 records the destination root.
- `AGENTS.md`: rules, checks and conventions for coding agents.

- Dashboard tabs: **Organize** makes a read-only plan for a configured root, shows each video's new name, type, confidence, status, reasons, collisions and steps, and moves only the rows the administrator selects after a confirmation dialog. **History** lists every move with its state and steps and can undo a finished move (or finish an interrupted undo) after a confirmation dialog.
- `GET /JumpStart/Operations` entries include `PrimaryDestinationPath`, the destination of the operation's first file move, so the history can name each item.

- With automatic organization turned on, Jump Start watches the inbox and checks each download until it has finished arriving (unchanged size over several checks, a settle delay, no `.part` or similar marker, not held open). A finished download is then planned for your approval; it never moves a file automatically.
- Scheduled task "Plan the inbox" (category Jump Start): prepares a plan for the inbox and shows it on the Organize tab, without moving anything. It has no schedule until you add one, and a plan that fails shows as a failed run.

- Optional IMDb ratings file: with "Use the IMDb ratings file" turned on, Jump Start downloads IMDb's official non-commercial ratings file once a day (scheduled task "Update IMDb ratings", or **Download IMDb ratings now** on the dashboard) and uses it for IMDb ratings without a key. It is preferred over OMDb's copy of the IMDb rating. A failed download or a damaged file keeps the ratings imported earlier. Database migration 5 stores the file (about 90 MB on disk). Administrator-only API: `GET /JumpStart/ImdbDataset`, `POST /JumpStart/ImdbDataset/Import`.

### Changed

- The dashboard is easier to use with a keyboard or a screen reader: buttons and checkboxes show a focus outline, "Show more" moves focus to the first new row, the Save and Remove buttons for each key say which key they change, and the notice stripe has more contrast in the light theme.

### Removed

- The stored setting `MaxConcurrentFileOperations`, which never had an effect. Jump Start moves one file at a time, so each move is verified before the next one starts. Settings saved with it still load.

### Fixed

- When Jump Start finds its own database damaged and moves it aside, it no longer closes the database connections of Jellyfin and other plugins on the same server.
- Undoing a move that returns a file to the inbox kept the page waiting about two minutes for Jellyfin to find a file it never indexes. It now finishes in about a second.
- A finished download in the inbox could wait up to 10 minutes before it was noticed, when its recheck fell due while the same file was still being checked. Such a recheck now runs as soon as the check ends.
- A rejected API key now shows only the reason (for example "The value is empty."), without the technical ending `(Parameter 'value')`.
- The settings page asked for confirmation that automatic rename + move would "move files without asking". That was never true and is now ruled out; the setting's description says it has no effect.
- Approving a move on the Organize tab always failed with "plan has expired", because a generated plan was never kept for the approval to find. Plans are now kept until the server restarts (the newest 16).
- Planning a root failed with a server error when TMDB could not be reached (no internet, outage, quota). Each item is now marked Blocked with a plain reason, and the rest of that plan stops asking the provider.
- Inbox files named like `Show.S01E02` or `Show.1x05` were not recognized as episodes, and a movie name ending in a year, such as `The.Matrix.1999`, was read as an episode.

### Notes

- API keys are not encrypted on disk, by decision: an encryption key on the same disk would not protect them, and a key lost on restart would make every saved key unreadable. They stay in a separate file that, on Linux and macOS, only the Jellyfin account can read, and the dashboard now says so.
- Media organization runs only when an administrator approves it on the dashboard's Organize tab or through the API. Automatic mode only prepares plans. The metadata engine has not yet been tested against the live TMDB and OMDb services with valid keys.
