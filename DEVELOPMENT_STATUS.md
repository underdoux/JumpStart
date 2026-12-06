# Development Status

> Read this file and inspect the source tree before continuing work in a new session. A feature counts as implemented only if its code and tests exist; documentation alone does not count.

**Last updated:** 2026-12-07
**Current phase:** Phase 2 — Project Foundation → **code complete; live-server spikes S1–S6 pending**
**Next phase:** Phase 3 — Branding

## Project identity

| Item | Value |
|---|---|
| Product | Jump Start — Jellyfin Metadata Enricher & Intelligent Media Organizer |
| Namespace / assembly | `JumpStart` / `JumpStart.dll` |
| Plugin GUID | `869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2` (permanent) |
| Version | 0.1.0 (unreleased) |
| Target | Jellyfin 12.x, compiled against 12.0.0, `targetAbi 12.0.0.0`, `net10.0` |
| Branches | `main` (Phase 1 docs), `feature/project-foundation` (Phase 2). Local only; no remote yet |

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
| Dashboard page (status, safety settings, write-only credentials) | `Configuration/configPage.html` | embedded-resource test; **not yet seen in a browser** |
| DI registration, startup hosted service | `ServiceRegistrator.cs`, `BackgroundJobs/StartupService.cs` | compile only (needs live server: S3) |
| SQLite database: integrity check, quarantine, backup, migrations | `Storage/JumpStartDatabase.cs` | ✅ 10 tests |
| Credential store (separate from config, 0600, no logging of values) | `Storage/FileSecretStore.cs` | ✅ 15 tests |
| Admin-only API: Health, Secrets | `Api/JumpStartController.cs` | ✅ controller tests (authorization attribute verified; real auth needs S2) |
| Core: `ConfidenceScore`, `ConfidenceLevel`, `SecretKind`, `CrossVolumeSourcePolicy`, `ISecretStore` | `Core/` | ✅ |
| Architecture tests (Core isolation, file-mutation confinement, no overwrite, version/GUID/ABI sync) | `tests/.../Architecture` | ✅ and verified to fail on injected violations |
| CI workflow, Dependabot | `.github/` | YAML parsed; steps emulated locally; **not yet run on GitHub** |
| `scripts/check-versions.sh` | `scripts/` | ✅ positive and negative case |
| `docs/DEVELOPMENT.md`, `CHANGELOG.md` | | |

## Build status (local, 2026-12-07)

- `dotnet build -c Release`: succeeded, 0 warnings, 0 errors (Jellyfin 12.0.0).
- Compatibility build against Jellyfin 12.4.0: succeeded, 0 warnings.
- `dotnet format --verify-no-changes`: clean.

## Test results (local, 2026-12-07)

- 62 passed, 0 failed, 0 skipped (Linux). Against Jellyfin 12.4.0: 61 passed (ABI test excluded by design).
- Windows run: not yet executed (will run in CI once the repository is on GitHub).

## Architecture decisions

ADR-001 … ADR-013 in [docs/ARCHITECTURE.md §11](docs/ARCHITECTURE.md#11-architecture-decision-records). ADR-012 (license) awaits owner confirmation. ADR-013 (credentials separate from configuration) added in Phase 2.

Phase 2 correction: Dependabot ignores `Jellyfin.*` and `Microsoft.Data.Sqlite` (server-provided; bumping them would raise the minimum Jellyfin version). See DEVELOPMENT_PLAN §3.

## Known issues / open verifications

- **Spikes S1–S6 not run** (plugin load, admin auth, hosted service, server-provided SQLite, targeted refresh, watched state). Phase 2 is not fully closed until S1–S4 pass.
- Dashboard JavaScript has not been exercised in a browser (depends on S1).
- Whether Jellyfin serializes enums in plugin API responses as strings (affects how the status line reads) is unverified.
- Credentials are stored unencrypted (file mode 0600 on Unix). Encryption with ASP.NET Core Data Protection is not implemented; it depends on whether the server registers it.
- OMDb limits and license come from third-party summaries; confirm before the OMDb adapter ships (Phase 4).

## Blockers (need the owner)

1. **No Jellyfin 12 test server.** Docker is not installed in WSL. Options: Docker Desktop with WSL integration, or Jellyfin installed natively.
2. **No GitHub remote.** Nothing has been pushed; CI has not run on GitHub.
3. **License not confirmed** (recommended GPL-3.0-or-later) and copyright holder name unknown. No `LICENSE` file exists yet; the repository must not be made public before this is settled.

## Next actions

1. Owner resolves the blockers above.
2. Run spikes S1–S6 on Jellyfin 12; fix anything they reveal; record results here.
3. Phase 3 — Branding (can start without the blockers).
