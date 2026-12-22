<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="branding/logo/jumpstart-horizontal-dark.svg">
    <img src="branding/logo/jumpstart-horizontal.svg" alt="Jump Start" width="360">
  </picture>
</p>

# Jump Start

**Jellyfin Metadata Enricher & Intelligent Media Organizer**

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Jellyfin%2012.x-00A4DC)](https://jellyfin.org)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com)
[![Version](https://img.shields.io/badge/version-0.1.2%20pre--release-orange)](CHANGELOG.md)
[![Status](https://img.shields.io/badge/status-pre--release-orange)](DEVELOPMENT_STATUS.md)
[![CI](https://github.com/underdoux/JumpStart/actions/workflows/ci.yml/badge.svg)](https://github.com/underdoux/JumpStart/actions/workflows/ci.yml)
[![Code style](https://img.shields.io/badge/code%20style-analyzers%20%2B%20StyleCop-blueviolet)](.editorconfig)
[![PRs Welcome](https://img.shields.io/badge/PRs-welcome-brightgreen)](docs/DEVELOPMENT.md)

> ⚠️ **Pre-release 0.1.2, for trying out.** Every feature is built and has automatic tests, but Jump Start has not yet been tried on a real library with real provider keys. Try it on a test server or after a backup. Dry run is on by default, and no file moves without an administrator's approval. Progress is tracked in [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md).

Jump Start is a native plugin for [Jellyfin](https://jellyfin.org) 12.x. It is planned to combine two systems:

- **Universal metadata enricher.** Field-level merging of metadata from TMDB, OMDb/IMDb, TheTVDB, Trakt, AniList and Fanart.tv, with per-field provenance and transparent multi-provider ratings. _(Implemented for TMDB, OMDb, TheTVDB for series and episodes, Trakt ratings, AniList scores for anime, Fanart.tv images and the optional official IMDb ratings file; live smoke test with real keys pending.)_
- **Intelligent media organizer.** Identifies movies, series, episodes and anime, then renames and moves files into a clean folder structure. Subtitles and sidecars move with their videos. Every operation has a dry run, needs approval, is journaled and can be rolled back. _(Plan review, choosing a match by hand, moves and undo work from the dashboard's Organize and History tabs. Automatic mode prepares plans and never moves a file by itself.)_

## Current status

| Phase                             | State                                                                                                                                                                                                             |
| --------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1. Research & architecture        | ✅ Done                                                                                                                                                                                                           |
| 2. Foundation                     | ✅ Done                                                                                                                                                                                                           |
| 3. Branding                       | ✅ Done                                                                                                                                                                                                           |
| 4. Metadata engine (TMDB + OMDb)  | ✅ Done — live smoke test pending                                                                                                                                                                                 |
| 5. Organizer foundation (planner) | ✅ Done                                                                                                                                                                                                           |
| 6. Safe Rename + Move             | ✅ Done — some live checks pending                                                                                                                                                                                |
| 7. Sidecars                       | ✅ Done                                                                                                                                                                                                           |
| 8. Automatic processing           | ✅ Done (plans only; moves wait for approval)                                                                                                                                                                     |
| 9. Dashboard                      | 🟡 All sections built; real-browser check open                                                                                                                                                                    |
| 10. Advanced                      | ✅ Built: Trakt ratings, AniList scores, Fanart.tv images, TheTVDB, the metadata quality score, duplicate candidates and missing-image fetching (absolute-number anime ordering waits for an authorized provider) |
| 11. GitHub automation             | ✅ Built: release workflow, plugin manifest, code checks and contributor templates                                                                                                                                |
| 12. QA and release                | 🟡 0.1.1 pre-release published; 0.1.2 (the Organize tab's known issues fixed) is ready to publish ([release readiness](docs/RELEASE_READINESS.md)); an install on a real server is open                                                       |

## Installing

Jump Start needs Jellyfin 12.x.

1. In Jellyfin, open _Dashboard → Plugins → Repositories_ and add a repository named `Jump Start` with the address `https://underdoux.github.io/JumpStart/manifest.json`.
2. Open the _Catalog_, choose **Jump Start** and install it.
3. Restart Jellyfin. Jump Start appears under _Dashboard → Plugins_ and in the sidebar.

Each release is also attached to [GitHub Releases](https://github.com/underdoux/JumpStart/releases) with its MD5 and SHA-256 checksums.

## Documentation

| Document                                               | Contents                                                        |
| ------------------------------------------------------ | --------------------------------------------------------------- |
| [Product requirements](docs/PRD.md)                    | Goals, requirements, safe defaults                              |
| [Architecture](docs/ARCHITECTURE.md)                   | Components, data flow, security risks, decision records         |
| [Jellyfin integration](docs/JELLYFIN_INTEGRATION.md)   | SDK compatibility report, library synchronization, distribution |
| [Provider analysis](docs/PROVIDER_ANALYSIS.md)         | Provider APIs, limits, licensing, Unified Score formula         |
| [File organization](docs/FILE_ORGANIZATION.md)         | Naming templates, folder layout, sidecars                       |
| [File operation safety](docs/FILE_OPERATION_SAFETY.md) | Dry run, collisions, journal, rollback, recovery                |
| [Development plan](docs/DEVELOPMENT_PLAN.md)           | Roadmap, CI/CD, release process                                 |
| [Brand guidelines](docs/BRAND_GUIDELINES.md)           | Logo files, colours, typography, usage rules                    |
| [Development guide](docs/DEVELOPMENT.md)               | Building, testing, local Jellyfin server                        |
| [Development status](DEVELOPMENT_STATUS.md)            | Phase progress, build/test results, open issues, next actions   |
| [Agent guide](AGENTS.md)                               | Rules and conventions for coding agents                         |
| [Changelog](CHANGELOG.md)                              | Notable changes per release                                     |
| [Contributing](CONTRIBUTING.md)                        | How to build, test and send a change                            |
| [Security policy](SECURITY.md)                         | How to report a vulnerability privately                         |
| [Code of conduct](CODE_OF_CONDUCT.md)                  | How we treat each other                                         |

## Compatibility

| Component       | Version                        |
| --------------- | ------------------------------ |
| Jellyfin Server | 12.x (compiled against 12.0.0) |
| .NET            | 10                             |

## Building from source

```bash
dotnet restore JumpStart.slnx --locked-mode
dotnet build JumpStart.slnx -c Release --no-restore
dotnet test JumpStart.slnx -c Release --no-build
```

See [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) for the full guide, including the local Jellyfin test server.

## License

Copyright © 2026 Ajie Wibowo

Jump Start is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. See [LICENSE](LICENSE).

## Disclaimer

Jump Start is an independent community project. It is not affiliated with or endorsed by the Jellyfin project, TMDB, IMDb, TheTVDB, Trakt, AniList, Fanart.tv or any other provider. You are responsible for complying with each provider's terms of use when you configure your own API keys.

This product uses the TMDB API but is not endorsed or certified by TMDB. Information courtesy of IMDb (https://www.imdb.com). Used with permission. Ratings data from OMDb is licensed under CC BY-NC 4.0. The dashboard lists every data source under **Data sources and credits** on the Settings tab.
