<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="branding/logo/jumpstart-horizontal-dark.svg">
    <img src="branding/logo/jumpstart-horizontal.svg" alt="Jump Start" width="360">
  </picture>
</p>

# Jump Start

**Jellyfin Metadata Enricher & Intelligent Media Organizer**

> ⚠️ **Early development.** Jump Start is not usable yet. Metadata enrichment and media organization are still being built. Do not install it on a server you rely on. Progress is tracked in [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md).

Jump Start is a native plugin for [Jellyfin](https://jellyfin.org) 12.x. It is planned to combine two systems:

- **Universal metadata enricher.** Field-level merging of metadata from TMDB, OMDb/IMDb, TheTVDB, Trakt, AniList and Fanart.tv, with per-field provenance and transparent multi-provider ratings.
- **Intelligent media organizer.** Identifies movies, series, episodes and anime, then renames and moves files into a clean folder structure. Subtitles and sidecars move with their videos. Every operation has a dry run, needs approval, is journaled and can be rolled back.

## Documentation

| Document | Contents |
|---|---|
| [Product requirements](docs/PRD.md) | Goals, requirements, safe defaults |
| [Architecture](docs/ARCHITECTURE.md) | Components, data flow, security risks, decision records |
| [Jellyfin integration](docs/JELLYFIN_INTEGRATION.md) | SDK compatibility report, library synchronization, distribution |
| [Provider analysis](docs/PROVIDER_ANALYSIS.md) | Provider APIs, limits, licensing, Unified Score formula |
| [File organization](docs/FILE_ORGANIZATION.md) | Naming templates, folder layout, sidecars |
| [File operation safety](docs/FILE_OPERATION_SAFETY.md) | Dry run, collisions, journal, rollback, recovery |
| [Development plan](docs/DEVELOPMENT_PLAN.md) | Roadmap, CI/CD, release process |
| [Brand guidelines](docs/BRAND_GUIDELINES.md) | Logo files, colours, typography, usage rules |

## Compatibility

| Component | Version |
|---|---|
| Jellyfin Server | 12.x |
| .NET | 10 |

## License

Copyright © 2026 Ajie Wibowo

Jump Start is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. See [LICENSE](LICENSE).

## Disclaimer

Jump Start is an independent community project. It is not affiliated with or endorsed by the Jellyfin project, TMDB, IMDb, TheTVDB, Trakt, AniList, Fanart.tv or any other provider. You are responsible for complying with each provider's terms of use when you configure your own API keys.
