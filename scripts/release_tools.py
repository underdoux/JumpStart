#!/usr/bin/env python3
"""Packaging and repository-manifest tools for Jump Start releases.

Uses only the Python standard library, so it runs on a bare CI runner.

  package   Builds jumpstart_X.Y.Z.0.zip (meta.json + the plugin DLL), its MD5 and
            SHA-256 files, and the release notes.
  manifest  Adds one version to a Jellyfin plugin repository manifest.
  verify    Checks that a ZIP has the MD5 that was recorded when it was built.

Jellyfin's package layout (docs/JELLYFIN_INTEGRATION.md section 8): a ZIP holding
meta.json and the plugin DLL at its root; the manifest checksum is the MD5 of the ZIP.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
import zipfile
from datetime import datetime, timezone
from pathlib import Path

REPOSITORY_URL = "https://github.com/underdoux/JumpStart"
# A fixed date inside the ZIP, so the same inputs always give the same bytes and checksum.
ZIP_DATE = (2020, 1, 1, 0, 0, 0)


class ReleaseError(Exception):
    """A problem that must stop the release, with a message for the log."""


def read_build_yaml(path: Path) -> dict:
    """Reads the flat build.yaml: scalars, folded (>) blocks and lists of scalars."""
    values: dict = {}
    lines = path.read_text(encoding="utf-8").splitlines()
    index = 0
    while index < len(lines):
        line = lines[index]
        index += 1
        if not line.strip() or line.startswith("#") or line.strip() == "---":
            continue
        match = re.match(r"^([A-Za-z][A-Za-z0-9_]*):\s*(.*)$", line)
        if not match:
            raise ReleaseError(f"build.yaml: cannot read line {index}: {line!r}")
        key, rest = match.group(1), match.group(2).strip()
        if rest in (">", "|"):
            block = []
            while index < len(lines) and (lines[index].startswith(" ") or not lines[index].strip()):
                block.append(lines[index].strip())
                index += 1
            text = " ".join(part for part in block if part) if rest == ">" else "\n".join(block).strip()
            values[key] = text
        elif rest == "":
            items = []
            while index < len(lines) and re.match(r"^\s+-\s+", lines[index]):
                items.append(unquote(re.sub(r"^\s+-\s+", "", lines[index]).strip()))
                index += 1
            values[key] = items
        else:
            values[key] = unquote(rest)
    for required in ("name", "guid", "version", "targetAbi", "overview", "description", "category", "owner", "artifacts"):
        if not values.get(required):
            raise ReleaseError(f"build.yaml: '{required}' is missing")
    if not re.fullmatch(r"\d+\.\d+\.\d+\.0", values["version"]):
        raise ReleaseError(f"build.yaml: version '{values['version']}' is not MAJOR.MINOR.PATCH.0")
    return values


def unquote(value: str) -> str:
    """Removes one pair of surrounding quotes."""
    if len(value) >= 2 and value[0] == value[-1] and value[0] in "\"'":
        return value[1:-1]
    return value


def changelog_section(path: Path, version: str, allow_unreleased: bool) -> str:
    """Returns the CHANGELOG text for MAJOR.MINOR.PATCH, which must be the newest released entry."""
    text = path.read_text(encoding="utf-8")
    headings = list(re.finditer(r"^## \[([^\]]+)\][^\n]*$", text, flags=re.MULTILINE))
    released = [h for h in headings if h.group(1).lower() != "unreleased"]
    wanted = None
    if released and released[0].group(1) == version:
        wanted = released[0]
    elif any(h.group(1) == version for h in released):
        raise ReleaseError(f"CHANGELOG.md: [{version}] is not the newest released entry")
    elif allow_unreleased:
        wanted = next((h for h in headings if h.group(1).lower() == "unreleased"), None)
    if wanted is None:
        raise ReleaseError(f"CHANGELOG.md: no '## [{version}]' entry; move the Unreleased notes under it first")
    following = next((h.start() for h in headings if h.start() > wanted.start()), None)
    end = following if following is not None else len(text)
    body = text[wanted.end():end]
    body = re.split(r"^\[[^\]]+\]:\s", body, maxsplit=1, flags=re.MULTILINE)[0]
    body = body.strip()
    if not body:
        raise ReleaseError(f"CHANGELOG.md: the entry for {version} is empty")
    return body


def plain_changelog(markdown: str) -> str:
    """Turns CHANGELOG Markdown into the short plain text Jellyfin shows."""
    lines = []
    for line in markdown.splitlines():
        line = line.strip()
        if not line:
            continue
        line = re.sub(r"^#+\s*", "", line)
        line = re.sub(r"\*\*([^*]+)\*\*", r"\1", line)
        line = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", line)
        lines.append(line)
    return "\n".join(lines)


def build_meta(config: dict, changelog: str, timestamp: str) -> dict:
    """The meta.json Jellyfin reads from inside the package."""
    return {
        "category": config["category"],
        "changelog": changelog,
        "description": config["description"],
        "guid": config["guid"],
        "imageUrl": config.get("imageUrl", ""),
        "name": config["name"],
        "overview": config["overview"],
        "owner": config["owner"],
        "targetAbi": config["targetAbi"],
        "timestamp": timestamp,
        "version": config["version"],
    }


def file_digest(path: Path, algorithm: str) -> str:
    digest = hashlib.new(algorithm)
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def write_zip(target: Path, entries: list[tuple[str, bytes]]) -> None:
    with zipfile.ZipFile(target, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        for name, data in entries:
            info = zipfile.ZipInfo(name, date_time=ZIP_DATE)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            archive.writestr(info, data)


def command_package(args: argparse.Namespace) -> int:
    root = Path(args.root)
    config = read_build_yaml(root / "build.yaml")
    version = config["version"]
    semver = version[: -len(".0")]
    if args.tag and args.tag != f"v{semver}":
        raise ReleaseError(f"tag {args.tag} does not match build.yaml version {version}")
    notes = changelog_section(root / "CHANGELOG.md", semver, allow_unreleased=args.dry_run)
    timestamp = args.timestamp or datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    meta = build_meta(config, plain_changelog(notes), timestamp)

    binaries = Path(args.binaries)
    entries = [("meta.json", (json.dumps(meta, indent=2, ensure_ascii=False) + "\n").encode("utf-8"))]
    for artifact in config["artifacts"]:
        if "/" in artifact or "\\" in artifact or not artifact.endswith(".dll"):
            raise ReleaseError(f"build.yaml: artifact '{artifact}' must be a plain DLL file name")
        source = binaries / artifact
        if not source.is_file():
            raise ReleaseError(f"{source} was not built")
        entries.append((artifact, source.read_bytes()))

    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    package = out / f"jumpstart_{version}.zip"
    write_zip(package, entries)
    md5 = file_digest(package, "md5")
    sha256 = file_digest(package, "sha256")
    (out / f"{package.name}.md5").write_text(f"{md5}  {package.name}\n", encoding="utf-8")
    (out / f"{package.name}.sha256").write_text(f"{sha256}  {package.name}\n", encoding="utf-8")
    (out / "meta.json").write_text(entries[0][1].decode("utf-8"), encoding="utf-8")

    manifest_url = args.manifest_url
    release_notes = "\n".join([
        notes,
        "",
        "## Install",
        "",
        f"Jump Start {semver} needs Jellyfin {config['targetAbi'][: -len('.0')]} or newer (12.x).",
        "",
        "1. In Jellyfin, open **Dashboard → Plugins → Repositories** (**Catalog → Settings** in some versions) and add this repository:",
        f"   `{manifest_url}`",
        "2. Open the catalog, choose **Jump Start** and install it.",
        "3. Restart Jellyfin.",
        "",
        "Dry run is on and automatic organization is off after installing, so no file moves until you approve a plan.",
        "",
        "## Checksums",
        "",
        f"- MD5 (used by the Jellyfin manifest): `{md5}`",
        f"- SHA-256: `{sha256}`",
        "",
    ])
    (out / "release-notes.md").write_text(release_notes, encoding="utf-8")

    print(f"package={package}")
    print(f"md5={md5}")
    print(f"sha256={sha256}")
    print(f"timestamp={timestamp}")
    return 0


def command_manifest(args: argparse.Namespace) -> int:
    root = Path(args.root)
    config = read_build_yaml(root / "build.yaml")
    meta = json.loads(Path(args.meta).read_text(encoding="utf-8"))
    if meta["guid"] != config["guid"] or meta["version"] != config["version"]:
        raise ReleaseError("meta.json does not belong to this build.yaml")
    if not re.fullmatch(r"[0-9a-f]{32}", args.checksum):
        raise ReleaseError("checksum must be the 32-character MD5 of the ZIP")
    if not args.source_url.startswith(f"{REPOSITORY_URL}/releases/download/"):
        raise ReleaseError(f"sourceUrl must point to a release of {REPOSITORY_URL}")

    manifest_path = Path(args.manifest)
    plugins = json.loads(manifest_path.read_text(encoding="utf-8")) if manifest_path.is_file() else []
    if not isinstance(plugins, list):
        raise ReleaseError("the manifest must be a JSON array")
    entry = next((p for p in plugins if p.get("guid") == config["guid"]), None)
    if entry is None:
        entry = {"guid": config["guid"], "versions": []}
        plugins.append(entry)
    if any(v.get("version") == config["version"] for v in entry.get("versions", [])):
        raise ReleaseError(f"the manifest already lists version {config['version']}; a published version is never replaced")

    entry.update({
        "name": config["name"],
        "description": config["description"],
        "overview": config["overview"],
        "owner": config["owner"],
        "category": config["category"],
        "imageUrl": config.get("imageUrl", ""),
    })
    version = {
        "version": config["version"],
        "changelog": meta["changelog"],
        "targetAbi": config["targetAbi"],
        "sourceUrl": args.source_url,
        "checksum": args.checksum,
        "timestamp": meta["timestamp"],
    }
    versions = [version] + list(entry.get("versions", []))
    versions.sort(key=lambda v: tuple(int(part) for part in v["version"].split(".")), reverse=True)
    ordered = {key: entry[key] for key in ("guid", "name", "description", "overview", "owner", "category", "imageUrl")}
    ordered["versions"] = versions
    plugins[plugins.index(entry)] = ordered
    manifest_path.write_text(json.dumps(plugins, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"manifest={manifest_path} versions={len(versions)}")
    return 0


def command_verify(args: argparse.Namespace) -> int:
    actual = file_digest(Path(args.zip), "md5")
    if actual != args.md5:
        raise ReleaseError(f"{args.zip}: MD5 is {actual}, expected {args.md5}")
    with zipfile.ZipFile(args.zip) as archive:
        names = sorted(archive.namelist())
        bad = archive.testzip()
    if bad is not None:
        raise ReleaseError(f"{args.zip}: {bad} is damaged")
    if "meta.json" not in names or any("/" in name for name in names):
        raise ReleaseError(f"{args.zip}: expected meta.json and DLLs at the root, found {names}")
    print(f"verified {args.zip} md5={actual} files={','.join(names)}")
    return 0


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)

    package = commands.add_parser("package", help="build the release ZIP, checksums and notes")
    package.add_argument("--root", default=".", help="repository root")
    package.add_argument("--binaries", required=True, help="folder with the built plugin DLL")
    package.add_argument("--out", required=True, help="output folder")
    package.add_argument("--tag", help="the release tag, vX.Y.Z; must match build.yaml")
    package.add_argument("--timestamp", help="UTC time for meta.json (ISO 8601); now when empty")
    package.add_argument("--manifest-url", default="https://underdoux.github.io/JumpStart/manifest.json")
    package.add_argument("--dry-run", action="store_true", help="use the Unreleased notes when the version has no entry yet")
    package.set_defaults(handler=command_package)

    manifest = commands.add_parser("manifest", help="add the built version to a repository manifest")
    manifest.add_argument("--root", default=".")
    manifest.add_argument("--manifest", required=True, help="manifest.json to update (created when missing)")
    manifest.add_argument("--meta", required=True, help="meta.json written by 'package'")
    manifest.add_argument("--checksum", required=True, help="MD5 of the uploaded ZIP")
    manifest.add_argument("--source-url", required=True, help="download address of the uploaded ZIP")
    manifest.set_defaults(handler=command_manifest)

    verify = commands.add_parser("verify", help="check a ZIP against its recorded MD5")
    verify.add_argument("--zip", required=True)
    verify.add_argument("--md5", required=True)
    verify.set_defaults(handler=command_verify)

    args = parser.parse_args(argv)
    try:
        return args.handler(args)
    except (ReleaseError, OSError, ValueError, KeyError) as error:
        print(f"::error::{error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
