# Development Status

> Read this file and inspect the source tree before continuing work in a new session. A feature counts as implemented only if its code and tests exist; documentation alone does not count.

**Last updated:** 2026-12-07
**Current phase:** Phase 4 — Metadata engine → **complete** (awaiting owner review; live smoke test with real API keys pending)
**Next phase:** Phase 5 — Organizer foundation (starts after owner review)

## Project identity

| Item | Value |
|---|---|
| Product | Jump Start — Jellyfin Metadata Enricher & Intelligent Media Organizer |
| Namespace / assembly | `JumpStart` / `JumpStart.dll` |
| Plugin GUID | `869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2` (permanent) |
| Version | 0.1.0 (unreleased) |
| Target | Jellyfin 12.x, compiled against 12.0.0, `targetAbi 12.0.0.0`, `net10.0` |
| Repository | https://github.com/underdoux/JumpStart (**public** since 2026-12-07), default branch `main` |
| Branches | `main` (Phases 1–3; protected: pull request plus the Linux and Windows CI checks required), `feature/metadata-engine` (Phase 4, pull request open) |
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

## Build status (local, 2026-12-07, after Phase 4)

- `dotnet build -c Release`: succeeded, 0 warnings, 0 errors (Jellyfin 12.0.0).
- Compatibility build against Jellyfin 12.4.0: succeeded, 0 warnings (run before the final dashboard-page edit; CI repeats it).
- `dotnet format --verify-no-changes`: clean.

## Test results (local, 2026-12-07, after Phase 4)

- 193 passed, 0 failed, 0 skipped (Linux).
- Provider tests use **synthetic** fixtures written from the TMDB and OMDb API references (`tests/fixtures/providers/README.md`), not recorded responses. They will be compared with real responses during the live smoke test.
- GitHub Actions on PR #1 (Phase 3): Linux 62 passed; Windows 61 passed + 1 skipped (Unix file-mode test, by design); latest Jellyfin (12.4.0) 61 passed.
- GitHub Actions on the Phase 2 pull request (old repository): Linux 62 passed; Windows 61 passed + 1 skipped (Unix file-mode test, by design); latest Jellyfin (12.4.0) 61 passed.
- Live spikes on Jellyfin 12.4.0: S1–S4 passed. See [JELLYFIN_INTEGRATION.md §7](docs/JELLYFIN_INTEGRATION.md#7-phase-2-spike-verify-before-building-on-it).

## Architecture decisions

ADR-001 … ADR-013 in [docs/ARCHITECTURE.md §11](docs/ARCHITECTURE.md#11-architecture-decision-records). ADR-012 (license) confirmed: GPL-3.0-or-later, Ajie Wibowo. ADR-013 (credentials separate from configuration) added in Phase 2.

Phase 2 correction: Dependabot ignores `Jellyfin.*` and `Microsoft.Data.Sqlite` (server-provided; bumping them would raise the minimum Jellyfin version). See DEVELOPMENT_PLAN §3.

## Known issues / open verifications

- **S5 (targeted refresh) and S6 (watched state after a move)** are moved to Phase 6, where they are tested with the real `LibrarySynchronizer`. Phase 6 cannot complete without them.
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

1. Owner reviews the Phase 4 pull request.
2. Owner enters TMDB and OMDb keys; run the live smoke test (movie, series, season, episode) and compare responses with the synthetic fixtures.
3. Phase 5 — Organizer foundation.
