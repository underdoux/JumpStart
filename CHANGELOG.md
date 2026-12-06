# Changelog

All notable changes to Jump Start are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- Plugin foundation for Jellyfin 12.x (`net10.0`, `targetAbi 12.0.0.0`) with permanent plugin GUID `869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2`.
- Configuration with safe defaults: dry run on, approval required, automatic organization off, minimum confidence 95, cross-volume sources kept.
- Dashboard page with status, safety settings and write-only provider credential fields.
- Administrator-only API: `GET /JumpStart/Health`, `GET /JumpStart/Secrets`, `PUT|DELETE /JumpStart/Secrets/{kind}`.
- SQLite storage with integrity check, quarantine of corrupt files, pre-migration backup and forward-only migrations.
- Credential store kept separate from the plugin configuration.
- CI workflow (build, tests, format check, compatibility build against the latest Jellyfin 12.x) and Dependabot configuration.

Metadata enrichment and media organization are **not** implemented yet.
