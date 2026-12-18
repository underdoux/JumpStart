# Contributing to Jump Start

Thank you for helping. Jump Start renames and moves people's media files, so a careless change can lose someone's library. Safety comes before speed in every change.

## Before you start

- Read [AGENTS.md](AGENTS.md). Its safety rules, checks and definition of done apply to every contributor, people and coding agents alike.
- Check [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md) for what is built, what is planned and the known issues.
- For a larger change, open an issue first so the approach can be agreed before you write code. Decisions already made are listed in [PRD §5](docs/PRD.md#5-confirmed-product-decisions-not-open-for-re-decision) and the ADRs in [ARCHITECTURE §11](docs/ARCHITECTURE.md#11-architecture-decision-records).

## Building and testing

[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) covers the .NET SDK, the build, the tests and a local Jellyfin test server. Run every check listed in AGENTS.md before you open a pull request; CI runs the same ones on Linux and Windows.

Tests use generated files in temporary folders only. Never add real media, recorded provider answers that contain personal data, or API keys to the repository.

## The safety rules in short

- Never delete media automatically and never overwrite a file.
- Only `SafeFileOperationService` moves media, and it writes to the journal before and after touching the filesystem.
- Every path is confined to its library root.
- When a file's state cannot be proven, leave it alone and mark the operation for attention.
- Keep the safe defaults: dry run on, automatic organization off, approval required.
- Never log, return or commit credentials.

A change to moves, rollback or recovery needs tests that inject a crash at each new boundary, and an update to [docs/FILE_OPERATION_SAFETY.md §12](docs/FILE_OPERATION_SAFETY.md).

## Pull requests

- Branch from the newest `main` (`feature/*`, `fix/*` or `docs/*`) and keep one topic per pull request.
- Use [Conventional Commits](https://www.conventionalcommits.org/) for the title; pull requests are squash-merged and the title becomes the commit.
- Fill in the pull request template: what changed for the reader, how, what you tested and what you did not.
- Update the documents listed under "Definition of done" in AGENTS.md in the same pull request.
- Adding a dependency or changing a safe default needs the maintainer's approval first.

## Reporting problems

- Bugs and ideas: open an issue with the matching form.
- Security problems: do not open a public issue. Follow [SECURITY.md](SECURITY.md).

By contributing you agree that your contribution is licensed under the project's [GPL-3.0-or-later](LICENSE) license, and you agree to follow the [code of conduct](CODE_OF_CONDUCT.md).
