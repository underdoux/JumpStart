# Development Plan

Covers branding direction, repository and CI/CD strategy, the release pipeline and the phased roadmap. Each phase ends with the same checklist: design → implementation → tests → build → review → docs → completion report in `DEVELOPMENT_STATUS.md`.

---

## 1. Branding direction

> **Done in Phase 3.** The final rules, files and measured contrast ratios are in [BRAND_GUIDELINES.md](BRAND_GUIDELINES.md); this section keeps the original direction.

**Concept.** A forward chevron springing off a stack of three aligned bars. The bars stand for an ordered library; the chevron for "jump start", momentum and playback.

**Palette**

| Role         | Name          | Hex       |
| ------------ | ------------- | --------- |
| Primary dark | Deep Navy     | `#0B1B33` |
| Primary      | Electric Blue | `#1E6BFF` |
| Accent       | Cyan          | `#22D3EE` |
| Light        | White         | `#FFFFFF` |
| Neutral      | Slate Gray    | `#8A94A6` |

Contrast targets: Electric Blue on Deep Navy and White on Electric Blue must both meet WCAG AA for large text. Measured in Phase 3: 3.78 and 4.56, both met.

**Typography.** Wordmark set in Inter (SIL Open Font License), converted to outlines in the SVG so no font is needed at runtime. The dashboard uses Jellyfin's own fonts and does not load a webfont.

**Distinctness from Jellyfin.** Jellyfin's mark is a purple-to-blue gradient triangle. Jump Start avoids triangles as the main shape, avoids purple and avoids the gradient. All README and dashboard text says "for Jellyfin" and never implies endorsement.

**Assets** (exact list from the master brief §28.3): SVG masters drawn by hand in code, PNG exports at 256/512/1024 px, `favicon.ico` (16/32/48), and a 1280×640 GitHub social preview. Every export is rendered and visually checked before it is called done. `imageUrl` in the plugin manifest points to the 512 px PNG.

---

## 2. Repository strategy

| Item                                               | Decision                                                                                                                                   |
| -------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------ |
| Default branch                                     | `main` (local repository already initialized on `main`)                                                                                    |
| Work branches                                      | `feature/<topic>`, `fix/<topic>` → pull request into `main`                                                                                |
| Commits                                            | Conventional Commits (`feat:`, `fix:`, `docs:`, `chore:`, `test:`, `ci:`, `refactor:`)                                                     |
| Releases                                           | Annotated tags `vX.Y.Z` on commits reachable from `main`                                                                                   |
| Remote                                             | https://github.com/underdoux/JumpStart                                                                                                     |
| Branch protection (recommended once remote exists) | Require PR + passing CI on `main`; block force pushes and deletion; allow admins to bypass in emergencies so the owner is never locked out |

### `.github/` contents (Phase 2 creates CI; Phase 11 completes the rest)

```
.github/
├── workflows/
│   ├── ci.yml                 build + test on push/PR to main
│   ├── code-quality.yml       format, analyzers, vulnerable packages
│   ├── dependency-review.yml  PR dependency diff review
│   ├── release.yml            tag → build → test → package → release → manifest
│   └── pages.yml              publishes manifest.json + branding to GitHub Pages
├── dependabot.yml
├── ISSUE_TEMPLATE/{bug_report.yml, feature_request.yml, config.yml}
├── PULL_REQUEST_TEMPLATE.md
└── SECURITY.md                (or root SECURITY.md; GitHub reads either)
```

---

## 3. Dependabot strategy

Implemented in [`.github/dependabot.yml`](../.github/dependabot.yml).

- **NuGet**, weekly. Minor and patch updates are grouped into one PR. Major updates are not in a group, so each one arrives as its own PR for individual review.
- **Ignored on purpose:** `Jellyfin.*` and `Microsoft.Data.Sqlite`. These are compile-only references to assemblies the Jellyfin **server** provides. Jump Start compiles against the **minimum** supported server (12.0.0, which ships Microsoft.Data.Sqlite 10.0.11). Bumping them would silently raise the minimum supported Jellyfin version, which is a release decision, not a routine update. _(Correction to the Phase 1 draft, which proposed a Dependabot group for Jellyfin packages.)_
- Instead, the CI job **"Compatibility with latest Jellyfin 12.x"** looks up the newest stable 12.x on NuGet on every run and builds and tests against it, so upcoming breaks show up early.
- **GitHub Actions**, weekly, grouped. Actions are pinned to commit SHAs with the version in a comment; Dependabot updates both.
- Updates run the full CI. No auto-merge is configured.

## 4. CI/CD architecture

### `ci.yml`

| Aspect            | Setting                                                                                                                                                                                                                                                                                  |
| ----------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Triggers          | `push` to `main`, `pull_request` to `main`, path filters for `src/**`, `tests/**`, build files, workflows                                                                                                                                                                                |
| Permissions       | `contents: read` only                                                                                                                                                                                                                                                                    |
| Runner            | `ubuntu-latest`; a second job on `windows-latest` for path and sanitization tests                                                                                                                                                                                                        |
| Steps             | checkout → `actions/setup-dotnet` (10.0.x, from `global.json`) → restore (locked mode) → validate versions (`scripts/check-versions`) → build Release with `TreatWarningsAsErrors` and nullable enabled → test with TRX + coverage → upload test results and the plugin DLL as artifacts |
| Compatibility job | Rebuilds against the newest `Jellyfin.*` 12.x to flag upcoming ABI breaks (non-blocking warning until 1.0, blocking after)                                                                                                                                                               |
| Forks             | No secrets are used by CI; fork PRs run unchanged and safely                                                                                                                                                                                                                             |

### `code-quality.yml`

`dotnet format --verify-no-changes`, Release build with `AnalysisMode=AllEnabledByDefault` + StyleCop, `dotnet list package --vulnerable --include-transitive` (fails on High/Critical), and `actionlint` on workflow files.

**Implemented (2026-12-18):** formatting and the analyzer build already run in `ci.yml`, so `code-quality.yml` holds the other two: `actionlint` (pinned version, installed through the Go module proxy, with the runner's `shellcheck`) and the vulnerable-package listing, read by `scripts/check_vulnerable_packages.py`, which also fails when the listing reports a problem. It runs on pull requests, on `main` and weekly.

### `dependency-review.yml`

`actions/dependency-review-action` on pull requests; fails on High severity; license deny list for licenses incompatible with GPL-3.0. Passing this check is reported as "no known issues found", never as "secure".

**Not built (decided 2026-12-18):** the dependency-graph comparison this action relies on could not be confirmed for this repository (the API answered 403 to the agent's token, and no SBOM is published), and a check that cannot run would either fail every pull request or pass without looking. Every new dependency already needs the owner's approval (AGENTS.md), which is where its license is reviewed, and known vulnerabilities are caught by the vulnerable-package check above and Dependabot. Revisit if the repository's dependency graph is confirmed on.

### Supply-chain hygiene

Third-party actions pinned to full commit SHAs (Dependabot keeps them current). Only GitHub-owned actions plus `actionlint` are used.

---

## 5. Release automation (`release.yml`)

Trigger: push of a tag matching `v[0-9]+.[0-9]+.[0-9]+`.

```
 1. checkout tag (fetch-depth 0)
 2. verify the tagged commit is an ancestor of origin/main      → else fail
 3. verify tag version == Directory.Build.props == build.yaml == CHANGELOG top entry
 4. setup .NET; restore (locked)
 5. build Release; run all tests                                  → fail stops release
 6. dotnet publish; collect JumpStart.dll (+ any private deps, never Jellyfin/MS shared ones)
 7. generate meta.json from build.yaml (version X.Y.Z.0, targetAbi, timestamp)
 8. zip → jumpstart_X.Y.Z.0.zip; compute MD5 (manifest) and SHA-256 (published)
 9. release notes from CHANGELOG section + compatibility + install steps
10. create GitHub Release "Jump Start vX.Y.Z" (pre-release for 0.x) and upload zip + checksums
11. download the uploaded zip back, recompute MD5, compare               → else fail
12. update manifest.json (prepend version entry) and publish via pages workflow
```

**Implemented (2026-12-18):** `.github/workflows/release.yml` with `scripts/release_tools.py`. Two changes from the outline: the manifest is kept on the `gh-pages` branch (GitHub Pages publishes that branch), so each release adds to the file that is already there and no Pages actions are needed; and `jprm` is not used, because the standard-library script is short and its output was checked by installing it on Jellyfin 12.4. Started by hand, the workflow is a dry run that publishes nothing.

Permissions: `contents: write` for the release job only, `pages: write` + `id-token: write` for the pages job only. No other secrets are required.

Packaging tool: Jellyfin's `jprm` (plugin repository manager) is evaluated in Phase 11. If it handles net10.0/targetAbi 12 correctly it is used; otherwise the small packaging script above is used. Either way the output is validated against the official package layout recorded in [JELLYFIN_INTEGRATION.md §8](JELLYFIN_INTEGRATION.md#8-distribution).

Publishing a public release always requires the owner's explicit go-ahead.

---

## 6. Roadmap

| Phase                                                                                                                                                                                               | Scope                                                                                                                                                                                                                                                                                                                                                                                                                                                          | Exit criteria                                                                                                                                                                                                                                                                                                                                                                        |
| --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| **1. Research & architecture** ✅                                                                                                                                                                   | This document set                                                                                                                                                                                                                                                                                                                                                                                                                                              | Docs reviewed by owner                                                                                                                                                                                                                                                                                                                                                               |
| **2. Foundation** ✅ (S5–S6 moved to Phase 6)                                                                                                                                                       | Solution, `Directory.Build.props`, analyzers, `Plugin` with GUID, configuration model + minimal config page, DI registrator, logging, SQLite store + migrations, core models/interfaces, architecture tests, `ci.yml`, spikes S1–S6                                                                                                                                                                                                                            | Builds with zero warnings; tests green; plugin loads on Jellyfin 12 (requires a dev server)                                                                                                                                                                                                                                                                                          |
| **3. Branding** ✅                                                                                                                                                                                  | All assets, `BRAND_GUIDELINES.md`, README header                                                                                                                                                                                                                                                                                                                                                                                                               | Every asset rendered and checked on light/dark                                                                                                                                                                                                                                                                                                                                       |
| **4. Metadata engine** ✅ (live smoke test with real keys pending; IMDb dataset import built later, on 2026-12-18)                                                                                  | TMDB + OMDb adapters, optional IMDb dataset import, matching engine, aggregation + provenance, rating store + native rating fields, Movie/Series/Season/Episode providers                                                                                                                                                                                                                                                                                      | Recorded-fixture tests; live smoke test with owner's keys                                                                                                                                                                                                                                                                                                                            |
| **5. Organizer foundation** ✅                                                                                                                                                                      | Scanner, classification, template engine, sanitizer, planner, collision detector (all read-only)                                                                                                                                                                                                                                                                                                                                                               | Corpus tests; hostile-input tests                                                                                                                                                                                                                                                                                                                                                    |
| **6. Safe Rename + Move** ✅ (live repeat of the watched-state check pending)                                                                                                                       | `SafeFileOperationService`, journal, rollback, recovery, cross-volume protocol, library sync                                                                                                                                                                                                                                                                                                                                                                   | Full fault-injection suite green                                                                                                                                                                                                                                                                                                                                                     |
| **7. Sidecars** ✅                                                                                                                                                                                  | Detection, association, renaming, NFO/artwork/chapter handling                                                                                                                                                                                                                                                                                                                                                                                                 | Sidecar matrix tests                                                                                                                                                                                                                                                                                                                                                                 |
| **8. Automatic processing** ✅ (inbox watcher, stability monitor, queue, approval gate, `ItemAdded` and the "Plan the inbox" task; everything only plans)                                           | Inbox watcher, stability monitor, `ItemAdded`, queues, scheduled tasks                                                                                                                                                                                                                                                                                                                                                                                         | Soak test with simulated slow downloads                                                                                                                                                                                                                                                                                                                                              |
| **9. Dashboard** 🟡 (every D-1 section built: Settings, Organize with the inbox queue, History, Ratings, Maintenance; accessibility pass done in code; live and keyboard-only walkthrough open)     | All sections from the brief, admin API, confirmation flows, accessibility pass                                                                                                                                                                                                                                                                                                                                                                                 | Manual walkthrough + keyboard-only check                                                                                                                                                                                                                                                                                                                                             |
| **10. Advanced** ✅                                                                                                                                                                                 | TVDB, Trakt, AniList, Fanart.tv, quality score, duplicates, artwork management (the Unified Score calculator was built early, in Phase 4; the IMDb dataset import was built on 2026-12-18 at the owner's request). Built 2026-12-18: Trakt ratings, AniList scores, Fanart.tv images, TheTVDB, the metadata quality score, duplicate candidates and artwork management (fetch missing images). Absolute-number anime ordering waits for an authorized provider | Per-feature tests                                                                                                                                                                                                                                                                                                                                                                    |
| **11. GitHub automation** ✅                                                                                                                                                                        | Remaining workflows, Dependabot, templates, community docs, Pages manifest                                                                                                                                                                                                                                                                                                                                                                                     | Workflows validated by `actionlint` and a dry-run tag on a fork or test tag. Started 2026-12-18: release workflow, package and manifest built (dry run passed on GitHub); code-quality workflow built; dependency review decided against (§4); issue forms, pull request template, CONTRIBUTING, SECURITY and CODE_OF_CONDUCT added. Dependabot was already set up. Built 2026-12-18 |
| **12. QA & release** 🟡 (started 2026-12-18: [RELEASE_READINESS](RELEASE_READINESS.md) maps every PRD requirement; 0.1.0 and 0.1.1 published as pre-releases on 2026-12-18, 0.1.2 on 2026-12-24) | Integration tests on Jellyfin 12 (sync, duplicates, watched state), security and performance review, docs review                                                                                                                                                                                                                                                                                                                                               | All §48 acceptance criteria evaluated; owner approves `v1.0.0`                                                                                                                                                                                                                                                                                                                       |

Releases `v0.x` (pre-release) follow phases 4, 6, 8 and 9 so the plugin can be tried early in dry-run mode.

### Phase 2 task list (done)

1. `global.json` (SDK 10.0.x), `JumpStart.slnx`, `Directory.Build.props` (version 0.1.0, nullable, warnings as errors, analyzers), `build.yaml`.
2. `src/JumpStart/JumpStart.csproj` referencing `Jellyfin.Controller`/`Jellyfin.Model`/`Jellyfin.Naming` 12.0.0 with `ExcludeAssets=runtime`; `FrameworkReference` to ASP.NET Core for controllers.
3. `Plugin.cs` (GUID `869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2`), `PluginConfiguration` with safe defaults, minimal embedded config page.
4. `ServiceRegistrator`, hosted-service skeleton for startup recovery, health endpoint `GET /JumpStart/Health` (admin only).
5. SQLite `Database` + migration runner + `schema_version`, with tests.
6. Core models and interfaces from ARCHITECTURE §3 (only those used in Phase 2–4; no speculative interfaces).
7. `tests/JumpStart.Tests` (xUnit) including architecture tests.
8. `.github/workflows/ci.yml`.
9. Run spikes S1–S6 on a local Jellyfin 12 server and record results.

---

## 7. Risks

| Risk                                                  | Impact                               | Mitigation                                                                        |
| ----------------------------------------------------- | ------------------------------------ | --------------------------------------------------------------------------------- |
| No Jellyfin dev server available (Docker absent)      | Spikes and integration tests blocked | Owner approves Docker Desktop WSL integration or a native Jellyfin install        |
| Jellyfin 12.x minor releases change plugin interfaces | Build or load failures               | Compile against 12.0.0; CI compatibility job on latest; Dependabot Jellyfin group |
| Provider terms or limits change (TVDB, Trakt)         | Feature loss                         | Adapters are optional and isolated; health monitor surfaces failures              |
| Watched state lost after moves                        | User trust                           | Spike S6 early; inbox model; `IUserDataManager` fallback                          |
| Misidentification                                     | Wrong moves                          | 95 default threshold; ambiguity penalty; dry run; rollback                        |
| Scope size                                            | Delays                               | Strict phase gates; advanced features after the core is solid                     |

## 8. Decisions needed from the owner

1. ✅ **GitHub repository URL** (resolved: https://github.com/underdoux/JumpStart, public).
2. ✅ **License** (resolved 2026-12-07: GPL-3.0-or-later, copyright Ajie Wibowo). Original recommendation: **GPL-3.0-or-later** (matches the official plugin template and most Jellyfin plugins; Jellyfin server itself is GPL-2.0). Needs confirmation and the copyright holder name.
3. ✅ **Jellyfin dev server for testing** (resolved: portable Jellyfin 12.4 via `scripts/dev-server.sh`).
4. **API keys for live smoke tests** (TMDB, OMDb), entered locally by the owner, never shared in chat.
