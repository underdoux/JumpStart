# Development Status

> Read this file and inspect the source tree before continuing work in a new session. A feature counts as implemented only if its code and tests exist; documentation alone does not count.

**Last updated:** 2026-12-07
**Current phase:** Phase 3 — Branding → **complete** (branch `feature/branding`, not yet pushed)
**Next phase:** Phase 4 — Metadata engine

## Project identity

| Item | Value |
|---|---|
| Product | Jump Start — Jellyfin Metadata Enricher & Intelligent Media Organizer |
| Namespace / assembly | `JumpStart` / `JumpStart.dll` |
| Plugin GUID | `869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2` (permanent) |
| Version | 0.1.0 (unreleased) |
| Target | Jellyfin 12.x, compiled against 12.0.0, `targetAbi 12.0.0.0`, `net10.0` |
| Repository | https://github.com/underdoux/JumpStart (**private**), default branch `main`. To be recreated with the rewritten history (see Blockers), then made public |
| Branches | `main` (Phases 1–2; Phase 2 merged via PR #1 in the old repository), `feature/branding` (Phase 3, local) |
| Commit author | `underdoux <327508+underdoux@users.noreply.github.com>` (history rewritten locally on 2026-12-07; trees unchanged) |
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
| README header (`<picture>`, light/dark) | `README.md` | renders only once pushed |
| Dashboard page header with inline mark (`currentColor`, `aria-hidden`) | `Configuration/configPage.html` | ✅ served by Jellyfin 12.4; mark checked on Jellyfin dark and light backgrounds |

## Build status (local, 2026-12-07, after Phase 3)

- `dotnet build -c Release`: succeeded, 0 warnings, 0 errors (Jellyfin 12.0.0).
- Compatibility build against Jellyfin 12.4.0: succeeded, 0 warnings.
- `dotnet format --verify-no-changes`: clean.

## Test results (local, 2026-12-07, after Phase 3)

- 62 passed, 0 failed, 0 skipped (Linux). Against Jellyfin 12.4.0: 61 passed (ABI test excluded by design).
- GitHub Actions on PR #1 (Phase 2; Phase 3 not yet run in CI): Linux 62 passed; Windows 61 passed + 1 skipped (Unix file-mode test, by design); latest Jellyfin (12.4.0) 61 passed.
- Live spikes on Jellyfin 12.4.0: S1–S4 passed. See [JELLYFIN_INTEGRATION.md §7](docs/JELLYFIN_INTEGRATION.md#7-phase-2-spike-verify-before-building-on-it).

## Architecture decisions

ADR-001 … ADR-013 in [docs/ARCHITECTURE.md §11](docs/ARCHITECTURE.md#11-architecture-decision-records). ADR-012 (license) confirmed: GPL-3.0-or-later, Ajie Wibowo. ADR-013 (credentials separate from configuration) added in Phase 2.

Phase 2 correction: Dependabot ignores `Jellyfin.*` and `Microsoft.Data.Sqlite` (server-provided; bumping them would raise the minimum Jellyfin version). See DEVELOPMENT_PLAN §3.

## Known issues / open verifications

- **S5 (targeted refresh) and S6 (watched state after a move)** are moved to Phase 6, where they are tested with the real `LibrarySynchronizer`. Phase 6 cannot complete without them.
- Dashboard JavaScript has not been exercised in a browser yet (the page is served correctly).
- Credentials are stored unencrypted (file mode 0600 on Unix). Encryption with ASP.NET Core Data Protection is not implemented; it depends on whether the server registers it.
- A rejected credential returns a message ending in `(Parameter 'value')`; cosmetic.
- OMDb limits and license come from third-party summaries; confirm before the OMDb adapter ships (Phase 4).
- repo.jellyfin.org publishes no checksums; the dev-server script pins hashes recorded at first download.
- Manifest `imageUrl` is not set yet; it needs the public URL of `branding/icons/jumpstart-icon.png` (Phase 11).
- The GitHub social preview must be uploaded by hand in the repository settings (no API).

## Blockers

**Repository recreation (approved by the owner on 2026-12-07).** The old commits of PR #1 contain the owner's personal e-mail address, and GitHub keeps pull request refs, so the repository is recreated rather than force-pushed. Waiting on the owner to delete the old repository (Settings → Delete) or grant the `delete_repo` scope (`gh auth refresh -h github.com -s delete_repo`). Then: recreate `underdoux/JumpStart`, push the rewritten `main`, make it public, push `feature/branding` and open its pull request, re-run CI.

Pending owner decisions (not blocking development):
- License variant: implemented as GPL-3.0-or-later; switch to GPL-3.0-only if that was intended.

## Next actions

1. Owner unblocks the repository recreation; then push, make public, open the Phase 3 pull request.
2. Owner reviews and merges the Phase 3 pull request.
3. Phase 4 — Metadata engine.
