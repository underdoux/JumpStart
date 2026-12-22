# Jump Start — Product Requirements Document

**Product:** Jump Start — Jellyfin Metadata Enricher & Intelligent Media Organizer
**Internal name:** `JumpStart`
**Plugin GUID:** `869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2` (permanent; never change)
**Document status:** Phase 1 — approved requirements baseline
**Last updated:** 2026-12-07

---

## 1. Problem

Jellyfin libraries degrade over time:

- Files arrive with inconsistent names (`movie_final_1080p.mkv`, `Film baru (1).mp4`), so Jellyfin's scanner misidentifies them or cannot identify them at all.
- Jellyfin's metadata pipeline takes the first provider that returns data for an item and only fills gaps from the others. There is no field-level choice (for example "title from TMDB, episode numbering from TVDB").
- Jellyfin stores one community rating and one critic rating per item. Users who care about IMDb, TMDB and Trakt ratings side by side cannot see them.
- Reorganizing a library by hand is slow and risky: subtitles get orphaned, sidecars get lost, and a mistaken move cannot be undone.

## 2. Product goals

| #   | Goal                                                           | Measured by                                                                                                                                  |
| --- | -------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------- |
| G1  | Correct identification of movies, series, seasons and episodes | ≥ 95% of a labeled test corpus reaches "High" or "Exact" confidence with the correct match; 0 wrong matches above the auto-execute threshold |
| G2  | Field-level multi-provider metadata                            | Every merged field records its source provider                                                                                               |
| G3  | Transparent multi-provider ratings                             | Each provider rating kept separately; Unified Score formula documented and reproducible                                                      |
| G4  | Safe Rename + Move                                             | No data loss in the fault-injection test suite; every operation journaled and, where conditions allow, reversible                            |
| G5  | Hands-off operation when the user opts in                      | Automatic mode organizes high-confidence new media without intervention                                                                      |
| G6  | Native Jellyfin experience                                     | Ships as a standard plugin, configured from the Jellyfin dashboard, installable from a plugin repository URL                                 |

## 3. Non-goals

- Jump Start is not a downloader, indexer or replacement for Sonarr/Radarr. It does not fetch media.
- It does not modify media file contents or subtitle contents.
- It does not scrape websites whose terms forbid it, and it does not ship shared API keys.
- It does not replace Jellyfin's library database. It cooperates with it through supported interfaces.
- Music, books and photos are out of scope for 1.0.

## 4. Users

| Persona               | Need                                                                                    |
| --------------------- | --------------------------------------------------------------------------------------- |
| **Home server owner** | Drop files in a folder and get a clean, correctly labeled library                       |
| **Library curator**   | Fine control: provider priority per field, naming templates, previews before any change |
| **Anime collector**   | Correct absolute vs. season numbering, AniList data, specials handled properly          |
| **Cautious admin**    | Dry run, approval, history and rollback before trusting automation                      |

## 5. Confirmed product decisions (not open for re-decision)

1. Product name: **Jump Start**. Default branch: `main`.
2. Organization is **Rename + Move** treated as one logical operation.
3. **Manual** and **Automatic** execution both exist and share **one** processing pipeline.
4. **Dry Run** is mandatory before the first execution.
5. Automatic mode requires explicit activation.
6. Low-confidence matches always go to manual review.
7. Collisions never cause a silent overwrite. Deletion of user media is never automatic.
8. Every filesystem operation is journaled. Rollback is supported where filesystem conditions allow.
9. Subtitle and sidecar associations are preserved.
10. Jellyfin synchronization happens after a successful filesystem operation.
11. Dependabot, GitHub Actions CI and automated GitHub Releases are configured.
12. Original, professional Jump Start branding is created.

## 6. Functional requirements

Priority: **P0** = required for 1.0, **P1** = target for 1.0, **P2** = after 1.0.

### 6.1 Metadata enrichment

| ID   | Requirement                                                                          | Priority |
| ---- | ------------------------------------------------------------------------------------ | -------- |
| M-1  | Native Jellyfin metadata providers for Movie, Series, Season, Episode                | P0       |
| M-2  | TMDB adapter (search, details, credits, images, external IDs, keywords, collections) | P0       |
| M-3  | OMDb adapter (IMDb rating, Rotten Tomatoes, Metacritic)                              | P0       |
| M-4  | IMDb official non-commercial dataset import for ratings (optional, user-enabled)     | P1       |
| M-5  | TVDB v4 adapter (episode ordering, absolute numbering)                               | P1       |
| M-6  | Trakt adapter (ratings, community stats)                                             | P1       |
| M-7  | AniList adapter (anime)                                                              | P1       |
| M-8  | Fanart.tv adapter (logos, clear art, banners)                                        | P1       |
| M-9  | MyAnimeList, Wikidata adapters                                                       | P2       |
| M-10 | Field-level provider priority, user-configurable                                     | P0       |
| M-11 | Provenance per field, viewable in the dashboard                                      | P0       |
| M-12 | Respect Jellyfin locked fields and locked items; never overwrite manual edits        | P0       |
| M-13 | Metadata quality score and missing-data detection                                    | P1       |

### 6.2 Ratings

| ID  | Requirement                                                                      | Priority |
| --- | -------------------------------------------------------------------------------- | -------- |
| R-1 | Store every provider rating separately (score, max, votes, updated, URL)         | P0       |
| R-2 | Choose which rating Jellyfin's `CommunityRating` / `CriticRating` fields display | P0       |
| R-3 | Optional Unified Score with configurable weights and documented Bayesian formula | P1       |
| R-4 | Missing ratings excluded, never counted as zero                                  | P0       |

### 6.3 Identification

| ID  | Requirement                                                                    | Priority |
| --- | ------------------------------------------------------------------------------ | -------- |
| I-1 | Identify from external IDs first, then filename, folder and media properties   | P0       |
| I-2 | Confidence score with bands: Exact ≥ 95, High 80–94, Medium 60–79, Review < 60 | P0       |
| I-3 | Same-title/different-year disambiguation; alternative and localized titles     | P0       |
| I-4 | Manual matching from the dashboard                                             | P0       |
| I-5 | Content-type classification (movie, episode, special, extra, trailer, anime)   | P0       |

### 6.4 Organization

| ID   | Requirement                                                                      | Priority |
| ---- | -------------------------------------------------------------------------------- | -------- |
| O-1  | Read-only scanner and planner, separate from execution                           | P0       |
| O-2  | Naming templates with tokens, format specifiers and conditional sections         | P0       |
| O-3  | Movie, series, season, episode, anime, specials and multi-version layouts        | P0       |
| O-4  | Multi-episode files and multi-part movies                                        | P1       |
| O-5  | Sidecar handling (subtitles with language/forced/SDH, NFO, artwork, chapters)    | P0       |
| O-6  | Dry run preview with per-item approve/skip                                       | P0       |
| O-7  | Collision detection and resolution workflow                                      | P0       |
| O-8  | Operation journal, history, rollback, crash recovery                             | P0       |
| O-9  | Cross-volume move with checksum verification                                     | P0       |
| O-10 | Automatic mode: inbox watching and new-item detection with file-stability checks | P0       |
| O-11 | Targeted Jellyfin library refresh after moves                                    | P0       |
| O-12 | Duplicate candidate detection                                                    | P2       |

### 6.5 Dashboard

| ID  | Requirement                                                                            | Priority |
| --- | -------------------------------------------------------------------------------------- | -------- |
| D-1 | Overview, Providers, Ratings, Organizer settings, Preview, Queue, History, Maintenance | P0       |
| D-2 | Credentials are write-only in the UI and API                                           | P0       |
| D-3 | Confirmation dialog for every significant or destructive action                        | P0       |
| D-4 | Responsive and keyboard accessible, using Jellyfin's own styles                        | P0       |

## 7. Safe defaults (first install)

| Setting                                    | Default                             |
| ------------------------------------------ | ----------------------------------- |
| Manual organization                        | Enabled                             |
| Automatic organization                     | **Disabled**                        |
| Automatic Rename + Move                    | **Disabled**                        |
| Dry run                                    | **Enabled**                         |
| Require approval                           | **Enabled**                         |
| Minimum confidence for automatic execution | **95**                              |
| Preserve existing metadata                 | Enabled                             |
| Collision protection                       | Enabled (cannot be turned off)      |
| Cross-volume source handling               | **Keep source** after verified copy |

## 8. Non-functional requirements

| Area           | Requirement                                                                                                       |
| -------------- | ----------------------------------------------------------------------------------------------------------------- |
| Compatibility  | Jellyfin Server 12.x (`targetAbi` 12.0.0.0), .NET 10                                                              |
| Responsiveness | No blocking calls on request threads; bounded background concurrency (default 2 file ops, 4 provider calls)       |
| Reliability    | Survives server restarts mid-operation with no data loss                                                          |
| Security       | Paths confined to configured roots; HTTPS only; provider hosts allow-listed; credentials never logged or returned |
| Compliance     | Each provider used under its published terms, with required attribution                                           |
| Testability    | Core logic has no Jellyfin dependency and is unit-testable                                                        |
| Observability  | Structured logs through Jellyfin's `ILogger`; per-provider health (last success, last error, rate-limit state)    |

## 9. Constraints and known platform limitations

These were verified against the Jellyfin 12.4.0 assemblies. See [JELLYFIN_INTEGRATION.md](JELLYFIN_INTEGRATION.md).

1. **Single rating fields.** Jellyfin items have one `CommunityRating` (0–10) and one `CriticRating` (0–100). Multi-provider ratings live in Jump Start's own store and are shown in the Jump Start dashboard; Jellyfin's standard clients will show only the two native fields.
2. **No path-move API.** Jellyfin has no supported call to "change an item's path". After a move, Jellyfin rediscovers the file through a targeted scan. Watched state follows the item through user-data keys derived from provider IDs, which must be confirmed by integration tests on a real server.
3. **No secret store.** Plugin configuration is stored as XML on the server. Jump Start minimizes exposure (a separate owner-only credentials file, write-only fields, log redaction) but stores keys as plain text and cannot provide a hardware-backed secret store (ARCHITECTURE ADR-016).
4. **Provider licensing.** TMDB, OMDb and IMDb datasets are licensed for non-commercial use. TVDB requires either a negotiated project key or a per-user subscriber PIN. Users supply their own keys.

## 10. Release criteria for 1.0

The acceptance criteria in the master brief (§48) apply in full. In short: every P0 requirement implemented and tested, plugin installs and loads on Jellyfin 12.x from the custom repository, fault-injection suite green, no known critical bugs or security issues, documentation complete.
