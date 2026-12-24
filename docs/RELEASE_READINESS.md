# Release readiness

**Checked:** 2026-12-18, against `main` at PR #50.
**Purpose:** before the first release, map every requirement in the [PRD](PRD.md) to what is built and how it was checked. "Built" means code and tests exist. "Live" means it was also checked on the Jellyfin 12.4 test server. Anything that needs the owner's own keys, media or browser is marked as an owner check.

## Summary

- Every P0 requirement is built and covered by tests. Three P0 items have a part that only a live check can prove: real provider keys (M-2, M-3), the dashboard in a real browser (D-4) and installing from the plugin repository (release criteria).
- Of the P1 requirements, one is built only in part: TheTVDB's absolute anime ordering (M-5) waits for an authorized provider. AniList (M-7) gives scores only.
- One P2 requirement is not built: MyAnimeList and Wikidata (M-9). The other P2 requirement, duplicate candidates (O-12), is built.
- No known bug can lose a file. Known issues are listed in [DEVELOPMENT_STATUS](../DEVELOPMENT_STATUS.md#known-issues--open-verifications); none is critical.
- The compliance gap is closed: TMDB's approved logo, supplied by the owner, is in the credits from 0.1.1 (0.1.0 has the text notice only), with IMDb's and Trakt's logos.
- Recommendation: release as **0.1.0, marked as a pre-release**. PRD §10 asks for a successful install from the custom repository before 1.0, and that cannot be checked until a release exists.

## Metadata enrichment (PRD §6.1)

| ID                                                        | Pri | Status                  | Evidence                                                                                                                                                            |
| --------------------------------------------------------- | --- | ----------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| M-1 Jellyfin providers for Movie, Series, Season, Episode | P0  | Built, live             | `Jellyfin/` providers; `JellyfinMappingTests`; listed and enabled on Jellyfin 12.4                                                                                  |
| M-2 TMDB adapter                                          | P0  | Built; owner check open | `Providers/Tmdb/`; `TmdbAdapterTests` with recorded fixtures; live 401 handling checked. A real key was never used because TMDB is unreachable from the test server |
| M-3 OMDb adapter                                          | P0  | Built; owner check open | `Providers/Omdb/`; `OmdbAdapterTests`. No real key used                                                                                                             |
| M-4 IMDb dataset import                                   | P1  | Built; owner check open | `ImdbDatasetImporter`, `ImdbRatingsReader`; `ImdbDatasetTests` with generated files. The real download was never run                                                |
| M-5 TheTVDB v4                                            | P1  | Partly built            | `TvdbAdapter` (titles, overviews, air dates, runtimes, status); `TvdbAdapterTests`. Absolute episode ordering is not built                                          |
| M-6 Trakt                                                 | P1  | Built                   | `TraktAdapter`; `TraktAdapterTests`                                                                                                                                 |
| M-7 AniList                                               | P1  | Built (scores)          | `AniListAdapter`; `AniListAdapterTests`. Scores only, no AniList numbering                                                                                          |
| M-8 Fanart.tv                                             | P1  | Built                   | `FanartTvAdapter`; `FanartTvAdapterTests`                                                                                                                           |
| M-9 MyAnimeList, Wikidata                                 | P2  | Not built               | After 1.0 by priority                                                                                                                                               |
| M-10 Field priority, configurable                         | P0  | Built                   | `FieldPriorityPolicy`; `FieldPriorityPolicyTests`, configuration tests                                                                                              |
| M-11 Provenance in the dashboard                          | P0  | Built                   | Ratings tab field sources; `MetadataControllerTests`; jsdom check                                                                                                   |
| M-12 Respect locked fields and items                      | P0  | Built, live             | Jellyfin enforces locks; the Ratings tab marks locked fields (`LockedFields`, `ItemLocked`); checked live on Jellyfin 12.4                                          |
| M-13 Quality score                                        | P1  | Built                   | `MetadataQualityCalculator`; `MetadataQualityCalculatorTests`                                                                                                       |

## Ratings (PRD §6.2)

| ID                                | Pri | Status | Evidence                                                                          |
| --------------------------------- | --- | ------ | --------------------------------------------------------------------------------- |
| R-1 Each rating stored separately | P0  | Built  | `ratings` table; `SqliteStoresTests`                                              |
| R-2 Choose the displayed rating   | P0  | Built  | `RatingSelector`; `RatingSelectorTests`                                           |
| R-3 Unified Score                 | P1  | Built  | `UnifiedScoreCalculator`; values checked by hand in `UnifiedScoreCalculatorTests` |
| R-4 Missing ratings are not zero  | P0  | Built  | `UnifiedScoreCalculatorTests` (renormalized weights, "insufficient data")         |

## Identification (PRD §6.3)

| ID                                                      | Pri | Status | Evidence                                                                                                                                        |
| ------------------------------------------------------- | --- | ------ | ----------------------------------------------------------------------------------------------------------------------------------------------- |
| I-1 External IDs first, then names and media properties | P0  | Built  | `MetadataAggregationEngine`, `ExternalIdTags`; runtime, episode and air-date checks; engine and planner tests                                   |
| I-2 Confidence bands                                    | P0  | Built  | `ConfidenceScore`; `ConfidenceScoreTests`                                                                                                       |
| I-3 Same title, different year; other titles            | P0  | Built  | Year scoring in `MatchScorer`; alternative titles from TMDB; `MediaIdentificationEngineTests`, engine tests                                     |
| I-4 Manual matching                                     | P0  | Built  | **Choose match** on the Organize tab; `ManualMatchTests`, controller tests, jsdom check                                                         |
| I-5 Content type classification                         | P0  | Built  | `MediaClassifier`, `AnimeRule`; parser and planner tests. An absolute-numbered anime file in the inbox (`Show - 153`) is not read as an episode |

## Organization (PRD §6.4)

| ID                                                     | Pri | Status                  | Evidence                                                                                                                                 |
| ------------------------------------------------------ | --- | ----------------------- | ---------------------------------------------------------------------------------------------------------------------------------------- |
| O-1 Read-only planner separate from execution          | P0  | Built                   | `OrganizationPlanner` never writes; "plan leaves source files untouched" tests                                                           |
| O-2 Naming templates                                   | P0  | Built                   | Six validated templates; template and configuration tests                                                                                |
| O-3 Movie, series, anime, specials and version layouts | P0  | Built                   | Planner tests. The Specials and Extras roots of ARCHITECTURE §5 do not exist; specials go to `Season 00` or `Specials` inside the series |
| O-4 Multi-episode files and multi-part movies          | P1  | Built                   | Multi-episode endings, `StackResolver` part indices; parser and planner tests                                                            |
| O-5 Sidecars                                           | P0  | Built                   | `SidecarPhase7Tests`, executor tests                                                                                                     |
| O-6 Preview with approve and skip per item             | P0  | Built                   | Organize tab, `approved=true`; controller tests, jsdom check                                                                             |
| O-7 Collisions                                         | P0  | Built                   | Planner and executor collision tests; nothing is ever overwritten                                                                        |
| O-8 Journal, history, rollback, recovery               | P0  | Built, live             | `SqliteOperationJournal`, `RecoveryService`; fault-injection tests; move and undo checked live                                           |
| O-9 Cross-volume move with checksums                   | P0  | Built; owner check open | Simulated cross-volume tests with SHA-256. A move between two real drives was not run                                                    |
| O-10 Automatic mode with stability checks              | P0  | Built                   | `InboxWatcherService`, `FileStabilityMonitor`; `InboxSoakTests`. By owner decision it only plans (ADR-015)                               |
| O-11 Targeted library refresh                          | P0  | Built, live             | `JellyfinFileLibrarySynchronizer`; checked live                                                                                          |
| O-12 Duplicate candidates                              | P2  | Built                   | Planner duplicate tests                                                                                                                  |

## Dashboard (PRD §6.5)

| ID                                                   | Pri | Status                          | Evidence                                                                                                        |
| ---------------------------------------------------- | --- | ------------------------------- | --------------------------------------------------------------------------------------------------------------- |
| D-1 All sections                                     | P0  | Built                           | Settings (status, providers, ratings, organizer), Organize (preview, queue), History, Ratings, Maintenance tabs |
| D-2 Write-only credentials                           | P0  | Built                           | `FileSecretStore`; configuration and controller tests; secrets rule in `ArchitectureTests`                      |
| D-3 Confirmation for significant actions             | P0  | Built                           | Confirmation dialogs for moves, undo, clearing the cache, fetching images and riskier settings; jsdom checks    |
| D-4 Responsive, keyboard accessible, Jellyfin styles | P0  | Built in code; owner check open | Accessibility pass in code, jsdom checks. Never opened in a real browser                                        |

## Safe defaults (PRD §7)

All hold in `PluginConfiguration` and are asserted by `PluginConfigurationTests`: automatic organization off, dry run on, minimum confidence 95, preserve existing metadata on, collision protection always on, cross-volume sources kept. Removing originals after a verified copy exists only as an opt-in setting.

Automatic rename and move stays off and approval stays required without a setting: automatic mode never moves a file, and the executor moves only an item a person approved (ADR-015). The two settings that said so but had no effect (`EnableAutomaticRenameMove`, `RequireApproval`) were removed on 2026-12-22; a settings file that still holds them loads as before.

## Non-functional requirements (PRD §8)

| Area           | Status      | Evidence                                                                                                                                                                                                                                                                                    |
| -------------- | ----------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Compatibility  | Built, live | Compiled against Jellyfin 12.0.0; CI also builds against the latest 12.x; loads on Jellyfin 12.4                                                                                                                                                                                            |
| Responsiveness | Built       | At most 4 provider requests in flight; files move one at a time (owner decision); `ConcurrencyGateTests`                                                                                                                                                                                    |
| Reliability    | Built       | Write-ahead journal and startup recovery; injected-crash tests at every boundary                                                                                                                                                                                                            |
| Security       | Built       | `PathValidator` confinement, HTTPS allow-list, no credentials in logs or responses; `ArchitectureTests`, `ProviderHttpClientTests`                                                                                                                                                          |
| Compliance     | Built       | Data sources and credits on the Settings tab, with the TMDB and IMDb notices and the OMDb license ([PROVIDER_ANALYSIS §1](PROVIDER_ANALYSIS.md#1-principles)); users supply their own keys. TMDB's approved logo, and IMDb's and Trakt's logos, are shown above their notices (after 0.1.0) |
| Testability    | Built       | Domain layers free of Jellyfin, enforced by `ArchitectureTests`; 651 tests                                                                                                                                                                                                                  |
| Observability  | Built       | `LoggerMessage` logging; `ProviderHealthMonitor` per provider                                                                                                                                                                                                                               |

## Release criteria (PRD §10)

| Criterion                                     | Status                                                                                                              |
| --------------------------------------------- | ------------------------------------------------------------------------------------------------------------------- |
| Every P0 requirement built and tested         | Met, with the owner checks above still open                                                                         |
| Installs and loads from the custom repository | Not checked yet: the release and the repository address exist since 2026-12-18; an install on a real server is open |
| Fault-injection suite green                   | Met: green on Linux and Windows in CI                                                                               |
| No known critical bug or security issue       | Met: none known; dependency scan in CI is clean                                                                     |
| Documentation complete                        | Met: README, user-facing CHANGELOG and the docs in this folder match the code                                       |

## Not built and not required for the first release

These appear in the architecture design but no requirement depends on them: the `metadata_history`, `manual_overrides` and `scan_index` tables (plans are kept in `organization_plans` since 2026-12-20), the Specials and Extras roots, and absolute anime ordering.

## Before the first release

Status on 2026-12-18:

1. ~~The owner chooses the version and approves the tag~~ done: the owner chose **0.1.0 as a pre-release** (GitHub marks every 0.x release as a pre-release).
2. ~~Move the CHANGELOG's Unreleased entries under the release version and date~~ done: `## [0.1.0] - 2026-12-18`.
3. ~~Tag `v0.1.0` on `main`~~ done: the owner published release `v0.1.0` on GitHub's Releases page on 2026-12-18 (the build environment cannot push tags). `release.yml` attached the package and checksums and wrote `manifest.json` to `gh-pages`.
4. ~~Switch on GitHub Pages for the `gh-pages` branch~~ done: the owner switched it on on 2026-12-18 and the Pages deployment succeeded. The repository address is `https://underdoux.github.io/JumpStart/manifest.json`.
5. ~~Add one of TMDB's approved logos to **Data sources and credits**~~ done after 0.1.0: the owner supplied the files on 2026-12-18; the "Alt short blue" logo is shown 12 px high, smaller than Jump Start's 36 px logo, and ships in 0.1.1.
6. ~~The owner publishes `v0.1.1`~~ done: published on GitHub's Releases page on 2026-12-18; `release.yml` attached the package and the manifest lists 0.1.1.0 above 0.1.0.0.
7. ~~The owner publishes `v0.1.2`~~ done: published as a pre-release on 2026-12-24; `release.yml` attached the package (MD5 and SHA-256 match the files), and the manifest lists 0.1.2.0 above 0.1.1.0.
8. After the release, install from the repository address on a Jellyfin 12 server and check that the plugin loads. That closes the last release criterion.
