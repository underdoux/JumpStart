# Development Guide

Setup, build and test instructions. The working rules, for agents and people, are in [AGENTS.md](../AGENTS.md).

## Requirements

| Tool            | Version                               | Notes                                                                                |
| --------------- | ------------------------------------- | ------------------------------------------------------------------------------------ |
| .NET SDK        | 10.0.100 or newer 10.0.x feature band | Pinned by `global.json` (`rollForward: latestFeature`)                               |
| Git             | any recent                            |                                                                                      |
| Bash            | any                                   | Runs `scripts/check-versions.sh` (Git Bash on Windows)                               |
| Jellyfin Server | 12.x                                  | Only for manual testing and integration tests; not needed to build or run unit tests |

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
- Provider tests use synthetic HTTP fixtures written from the API references; no test calls a live API or needs credentials.

## Local Jellyfin test server

`scripts/dev-server.sh` sets up a portable Jellyfin 12.4 with the official portable FFmpeg in `.jellyfin-dev/` (ignored by git, no sudo, Linux x64/WSL). Downloads are checked against pinned SHA-256 hashes.

```bash
scripts/dev-server.sh setup     # once: download and unpack, bind to 127.0.0.1:18096
scripts/dev-server.sh install   # build Release and copy JumpStart.dll into the server
scripts/dev-server.sh run       # start the server (foreground)
```

Open http://127.0.0.1:18096 (from Windows too, through WSL localhost forwarding). On first start, complete the setup wizard. After `install`, restart the server to load the new build.

Never add real media folders to this server. Use generated sample files only.

## Installing a build into another Jellyfin server

1. Stop Jellyfin.
2. Create `<jellyfin data>/plugins/JumpStart_<version>/` and copy **only** `JumpStart.dll` into it. Other assemblies come from the server. If you replace a DLL while the server runs, copy to a temporary name and rename; never overwrite a loaded DLL in place.
3. Start Jellyfin. Jump Start appears under _Dashboard → Plugins_ and in the sidebar. Jellyfin writes `meta.json` itself.

`<jellyfin data>` is `/var/lib/jellyfin` for Linux packages, `/config` in the official Docker image and `%LOCALAPPDATA%\jellyfin` on Windows. (Verified on the portable Linux build; S1 in [JELLYFIN_INTEGRATION.md §7](JELLYFIN_INTEGRATION.md#7-phase-2-spike-verify-before-building-on-it).)

## Releasing

A release is published only with the owner's go-ahead.

1. Move the Unreleased notes in `CHANGELOG.md` under `## [X.Y.Z] - YYYY-MM-DD` and set the version in `Directory.Build.props` and `build.yaml` (`scripts/check-versions.sh` must pass). Merge that through a pull request.
2. Tag the merged commit on `main`: `git tag vX.Y.Z <sha> && git push origin vX.Y.Z`. Without git, publish a release on GitHub instead (Releases → Draft a new release → choose a tag → type `vX.Y.Z` → target `main` → Publish release); that makes the tag. Leave its description empty to get the CHANGELOG notes.
3. `release.yml` builds, tests, packages, publishes the release (a pre-release for 0.x) and adds the version to `manifest.json` on the `gh-pages` branch. For a release made on GitHub's page it adds the package and checksums to that release instead, and never replaces a file already attached.
4. Make sure GitHub Pages publishes the `gh-pages` branch (Settings → Pages). The first release creates the branch, so this is set once, after it. The manifest is then at `https://underdoux.github.io/JumpStart/manifest.json`.

To try the packaging without publishing, run the Release workflow by hand (Actions → Release → Run workflow), or locally:

```bash
python3 -B scripts/release_tools.py package --binaries src/JumpStart/bin/Release/net10.0 --out dist --dry-run
(cd scripts && python3 -B -m unittest test_release_tools)
```

## Commits and branches

Conventional Commits (`feat:`, `fix:`, `docs:`, `test:`, `ci:`, `chore:`, `refactor:`). Work happens on `feature/*` or `fix/*` branches and is merged into `main` through pull requests. See [DEVELOPMENT_PLAN.md §2](DEVELOPMENT_PLAN.md#2-repository-strategy).
