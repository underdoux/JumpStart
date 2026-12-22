# Guide for coding agents

Jump Start is a Jellyfin 12 plugin (C#, .NET 10) with two parts: a metadata enricher, and an organizer that renames and moves the user's media files. A mistake in the organizer can lose someone's library, so the safety rules below outrank speed and convenience.

This file holds the rules that stay true between tasks. What is done and what comes next is in [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md); do not copy that list here.

## Start of every session

1. `git fetch --prune`, then `gh pr list --state all --limit 10`. Work also arrives from cloud sessions, so a local checkout is often behind.
2. `git status`. Keep changes you did not make.
3. Read **Next actions** and **Known issues** in [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md), from the newest `main` or the open PR's branch.
4. Read the document for the area you will change (table below), then the code. If a document and the code disagree, the code is right; fix the document in the same PR.

| Working on                               | Read first                                                                                                                 |
| ---------------------------------------- | -------------------------------------------------------------------------------------------------------------------------- |
| Moves, rollback, recovery, journal       | [docs/FILE_OPERATION_SAFETY.md](docs/FILE_OPERATION_SAFETY.md), especially §12 (what is really implemented)                |
| Scanning, parsing, naming, inbox routing | [docs/FILE_ORGANIZATION.md](docs/FILE_ORGANIZATION.md)                                                                     |
| Automatic mode                           | [docs/ARCHITECTURE.md §7–8](docs/ARCHITECTURE.md#7-execution-modes-one-pipeline)                                           |
| Jellyfin APIs, library refresh           | [docs/JELLYFIN_INTEGRATION.md](docs/JELLYFIN_INTEGRATION.md)                                                               |
| Watched status after a move              | [docs/WATCHED_STATE_CONTINUITY.md](docs/WATCHED_STATE_CONTINUITY.md)                                                       |
| Providers, ratings                       | [docs/PROVIDER_ANALYSIS.md](docs/PROVIDER_ANALYSIS.md)                                                                     |
| Dashboard                                | [docs/DASHBOARD_ORGANIZER_PLAN.md](docs/DASHBOARD_ORGANIZER_PLAN.md), [docs/BRAND_GUIDELINES.md](docs/BRAND_GUIDELINES.md) |
| Build, dev server, branches              | [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)                                                                                 |

## Safety rules

1. Never delete user media automatically, and never overwrite a file. No code outside `Storage/` may pass `overwrite: true`.
2. Only `SafeFileOperationService` (in `FileOperations/`) moves media. Automatic mode must call it too; there is no second move path.
3. Write the intent to the journal before touching the filesystem, and the result after.
4. Confine every path with `PathValidator`: sources to `OperationRoots.Source`, destinations to `OperationRoots.Destination`. The two differ only when an inbox item moves into a library root.
5. When the state of a file cannot be proven from its size, modification time and SHA-256, leave it alone and mark the operation `NeedsAttention`.
6. Keep the safe defaults: dry run on, automatic organization off, approval required, cross-volume sources kept.
7. Never log, return or commit credentials. Only `Providers/` and `Storage/` may read secret values. Do not open `secrets.json` or `.jellyfin-dev/admin-token` to show their contents.
8. Tests use `TestSupport/TempDirectory` and generated files only, never real media and never a live provider API.

## What needs the owner's approval

Ask before: merging a PR, starting a new phase, publishing a release or tag, adding a dependency, or changing a safe default. Never force-push, and never push to a remote other than `github.com/underdoux/JumpStart`.

Decisions already made are recorded in [PRD §5](docs/PRD.md#5-confirmed-product-decisions-not-open-for-re-decision), the ADRs in [ARCHITECTURE §11](docs/ARCHITECTURE.md#11-architecture-decision-records), and **Owner decisions** in DEVELOPMENT_STATUS. Do not reopen them without new evidence.

## Checks

Run all of these before committing; CI runs the same ones on Linux and Windows.

```bash
dotnet restore JumpStart.slnx --locked-mode
dotnet build JumpStart.slnx -c Release --no-restore
dotnet test JumpStart.slnx -c Release --no-build
dotnet format JumpStart.slnx --verify-no-changes --no-restore
scripts/check-versions.sh
(cd scripts && python3 -B -m unittest discover -p 'test_*.py')
```

Report only results you saw. If a test fails once and then passes, record it under **Known issues** instead of ignoring it.

A pull request that changes only Markdown, `docs/` or `branding/` still runs CI, so `main`'s required checks report, but the build and test steps are skipped. A push to `main` with only such changes runs no CI.

## Code conventions

- Warnings are errors (.NET analyzers `AllEnabledByDefault` plus StyleCop). Fix the cause; a suppression needs a `Justification`.
- Rules that often catch new code: static members come before instance members (SA1204); public members need complete XML docs with matching `<param>` names (SA1611, SA1612); `CancellationToken` is the last required parameter (CA1068); an implicit operator needs a named alternative such as `FromString` (CA2225).
- Use `ConfigureAwait(false)` in `src/`, and `LoggerMessage` source generators for logging.
- `Core/`, `Matching/`, `Aggregation/` and `Ratings/` stay free of Jellyfin, ASP.NET Core and SQLite. `ArchitectureTests` enforces this, the filesystem-mutation rule and the secrets rule.
- Compile against Jellyfin 12.0.0. Do not raise the `Jellyfin.*` or `Microsoft.Data.Sqlite` versions; that would raise the minimum server version.
- Repository content is written in English.

### Recipes

- **Database change:** append a migration to `Storage/SchemaMigrations.cs`. Never edit an existing one. Give old rows a meaning (for example, NULL `destination_root_path` means "same root").
- **New setting:** add it to `PluginConfiguration` with a safe default and clamping, to `configPage.html` (the field and its list in the script), and to the configuration tests.
- **New endpoint:** administrator-only (`RequiresElevation`), returns a user-safe message, 409 for refusals and 404 for unknown or expired items, plus controller tests. Anything that moves files also needs `approved=true`.
- **New service:** register it in `ServiceRegistrator.cs`.
- **New crash boundary in the executor:** add an injected-crash test with the fakes in `SafeFileOperationServiceTests`.

## Traps

- **Emby.Naming 12.0:** `EpisodeResolver` must be called with `supportsAbsoluteNumbers: true`. With `false` it fails on `S01E02` and reads `The.Matrix.1999` as S19E99. `MediaNameParser` filters false episodes in the inbox instead.
- **Plan status:** the executor accepts both `Ready` and `RequiresReview` items, because a person approved them. Automatic code must accept only `Ready`.
- **Settings without effect:** a setting may exist on the dashboard before its feature does. Any such setting is listed in DEVELOPMENT_STATUS under Known issues; there is none now.
- **Dev server:** `pgrep -f jellyfin` matches its own shell; check port 18096 instead. Restart the server after `scripts/dev-server.sh install`.
- **Merging with `gh pr merge --match-head-commit`** needs the full commit SHA.

## Commits and pull requests

- Branch from the newest `main`: `feature/*`, `fix/*` or `docs/*`. `main` is protected and takes changes only through a PR with green CI.
- Conventional Commits. PRs are squash-merged, and the PR title becomes the commit title.
- Commit as the identity in the repository's git config (a GitHub noreply address). Never put a personal e-mail address in a commit.
- One topic per PR. State what was tested and what was not.

## Definition of done

A change is finished when the checks pass and the documents match the code, in the same PR:

| Changed                             | Update                                                                         |
| ----------------------------------- | ------------------------------------------------------------------------------ |
| Anything                            | `DEVELOPMENT_STATUS.md`: phase table, test results, known issues, next actions |
| Behavior a user can see             | `CHANGELOG.md` under Unreleased                                                |
| Move, rollback or recovery behavior | `docs/FILE_OPERATION_SAFETY.md` §12                                            |
| Naming, parsing or routing          | `docs/FILE_ORGANIZATION.md`                                                    |
| Schema, components or a decision    | `docs/ARCHITECTURE.md` §3, §9 or §11                                           |
| Phase state                         | `README.md` status table and `docs/DEVELOPMENT_PLAN.md` §6                     |

Write what exists as done, and what does not as planned. A feature counts as implemented only when its code and tests exist.
