# Security policy

## Supported versions

Jump Start is in early development. Only the newest release receives security fixes. Until 1.0, every release is a pre-release.

## Reporting a vulnerability

Please do not report security problems in public issues, discussions or pull requests.

Report them privately through GitHub: open the repository's **Security** tab and choose **Report a vulnerability**. If that button is not shown, open an issue that only asks for a private way to report, with no details of the problem, and a maintainer will reply.

Please include what is affected, how to reproduce it, and what an attacker could do with it. You will get an answer as soon as the maintainer can look at it; a fix and a public advisory follow once the problem is confirmed.

## What is in scope

Especially welcome are reports about:

- media files being deleted, overwritten or moved outside the configured library folders, or a move that cannot be undone;
- API keys or other credentials appearing in logs, API responses, configuration files or the dashboard;
- plugin endpoints that a non-administrator can call;
- unsafe handling of answers from metadata providers or downloaded images.

Problems in Jellyfin itself belong to the [Jellyfin project](https://github.com/jellyfin/jellyfin/security).

## What a passing check means

Automated dependency and code checks report "no known issues found". They do not prove that the plugin is secure.
