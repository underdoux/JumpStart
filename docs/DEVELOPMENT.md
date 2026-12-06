# Development Guide

## Requirements

| Tool | Version | Notes |
|---|---|---|
| .NET SDK | 10.0.100 or newer 10.0.x feature band | Pinned by `global.json` (`rollForward: latestFeature`) |
| Git | any recent | |
| Bash | any | Runs `scripts/check-versions.sh` (Git Bash on Windows) |
| Jellyfin Server | 12.x | Only for manual testing and integration tests; not needed to build or run unit tests |

## Build and test

```bash
dotnet restore JumpStart.slnx --locked-mode
dotnet build JumpStart.slnx -c Release --no-restore
dotnet test JumpStart.slnx -c Release --no-build
dotnet format JumpStart.slnx --verify-no-changes   # style check, same as CI
scripts/check-versions.sh                            # version consistency, same as CI
```

The build treats every warning as an error and runs the .NET analyzers (`AllEnabledByDefault`) plus StyleCop. Fix warnings rather than suppressing them. A suppression needs a `Justification`.

### Lock files

`packages.lock.json` files are committed and CI restores in locked mode. After changing a package version in `Directory.Packages.props`, run `dotnet restore JumpStart.slnx` and commit the updated lock files.

### Building against a newer Jellyfin

Jump Start compiles against the **minimum** supported Jellyfin (`JellyfinVersion` in `Directory.Packages.props`). To check compatibility with a newer server:

```bash
dotnet restore JumpStart.slnx -p:JellyfinVersion=12.4.0 -p:RestoreLockedMode=false --force-evaluate
dotnet build JumpStart.slnx -c Release --no-restore -p:JellyfinVersion=12.4.0
```

Afterwards, restore the lock files (`git checkout -- '**/packages.lock.json'`) and run `dotnet restore JumpStart.slnx` again. Do not commit lock files built against a non-minimum version.

## Project layout

See [ARCHITECTURE.md §12](ARCHITECTURE.md#12-source-layout). Two rules are enforced by tests in `tests/JumpStart.Tests/Architecture`:

1. Code under `src/JumpStart/Core/` must not reference Jellyfin, ASP.NET Core or SQLite.
2. Only `FileOperations/` (user media, through `SafeFileOperationService`) and `Storage/` (Jump Start's own data files) may call filesystem-mutating APIs. Nothing outside `Storage/` may pass `overwrite: true`.

## Tests

- xUnit v3. Tests that touch the filesystem use `TestSupport/TempDirectory`, a fresh directory under the system temp folder that is deleted afterwards. **Never point a test at real media.**
- Provider tests (from Phase 4) use recorded HTTP fixtures; no test calls a live API or needs credentials.

## Installing a development build into Jellyfin

1. Build in Release.
2. Stop Jellyfin.
3. Create `<jellyfin data>/plugins/Jump Start_0.1.0.0/` and copy `src/JumpStart/bin/Release/net10.0/JumpStart.dll` into it. Copy **only** `JumpStart.dll`; the other assemblies come from the server.
4. Start Jellyfin and open *Dashboard → Plugins*. Jump Start should appear in the list and in the sidebar.

> These steps have not yet been confirmed on a running Jellyfin 12 server (spike S1 in [JELLYFIN_INTEGRATION.md §7](JELLYFIN_INTEGRATION.md#7-phase-2-spike-verify-before-building-on-it)). They will be updated with the verified procedure.

`<jellyfin data>` is `/var/lib/jellyfin` for Linux packages, `/config` in the official Docker image, and `%LOCALAPPDATA%\jellyfin` on Windows.

## Commits and branches

Conventional Commits (`feat:`, `fix:`, `docs:`, `test:`, `ci:`, `chore:`, `refactor:`). Work happens on `feature/*` or `fix/*` branches and is merged into `main` through pull requests. See [DEVELOPMENT_PLAN.md §2](DEVELOPMENT_PLAN.md#2-repository-strategy).
