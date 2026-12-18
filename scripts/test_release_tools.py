#!/usr/bin/env python3
"""Tests for scripts/release_tools.py. Run: python3 -m unittest discover -s scripts -p 'test_*.py'"""

from __future__ import annotations

import contextlib
import hashlib
import io
import json
import re
import shutil
import tempfile
import unittest
import zipfile
from pathlib import Path

import release_tools

ROOT = Path(__file__).resolve().parent.parent
TIMESTAMP = "2026-12-18T00:00:00Z"
CHANGELOG_RELEASED = """# Changelog

## [Unreleased]

## [0.1.0] - 2026-12-18

### Added

- **First** release with [docs](https://example.org).

## [0.0.9] - 2026-12-01

- Older.

[0.1.0]: https://github.com/underdoux/JumpStart/releases/tag/v0.1.0
"""


class ReleaseToolsTests(unittest.TestCase):
    def setUp(self) -> None:
        self.work = Path(tempfile.mkdtemp(prefix="jumpstart-release-"))
        self.addCleanup(shutil.rmtree, self.work, ignore_errors=True)
        self.repo = self.work / "repo"
        self.repo.mkdir()
        # The repository's build.yaml with its version pinned to the one these tests release, so that
        # raising the project version does not break them.
        build_yaml = re.sub(r'(?m)^version: .*$', 'version: "0.1.0.0"', (ROOT / "build.yaml").read_text(encoding="utf-8"))
        (self.repo / "build.yaml").write_text(build_yaml, encoding="utf-8")
        (self.repo / "CHANGELOG.md").write_text(CHANGELOG_RELEASED, encoding="utf-8")
        self.binaries = self.work / "bin"
        self.binaries.mkdir()
        (self.binaries / "JumpStart.dll").write_bytes(b"MZ generated test bytes")
        (self.binaries / "Other.dll").write_bytes(b"must not be packaged")

    def run_tool(self, *args: str) -> tuple[int, str]:
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = release_tools.main(list(args))
        return code, output.getvalue()

    def package(self, out: str = "out", *extra: str) -> tuple[int, str]:
        return self.run_tool(
            "package", "--root", str(self.repo), "--binaries", str(self.binaries),
            "--out", str(self.work / out), "--timestamp", TIMESTAMP, *extra)

    def test_package_holds_meta_and_the_listed_dll_at_the_root(self) -> None:
        code, output = self.package("out", "--tag", "v0.1.0")
        self.assertEqual(0, code, output)
        package = self.work / "out" / "jumpstart_0.1.0.0.zip"
        with zipfile.ZipFile(package) as archive:
            self.assertEqual(["JumpStart.dll", "meta.json"], sorted(archive.namelist()))
            meta = json.loads(archive.read("meta.json"))
        self.assertEqual("869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2", meta["guid"])
        self.assertEqual("0.1.0.0", meta["version"])
        self.assertEqual("12.0.0.0", meta["targetAbi"])
        self.assertEqual(TIMESTAMP, meta["timestamp"])
        self.assertEqual("Added\n- First release with docs.", meta["changelog"])
        self.assertTrue(meta["imageUrl"].startswith("https://raw.githubusercontent.com/underdoux/JumpStart/"))
        md5 = hashlib.md5(package.read_bytes()).hexdigest()
        self.assertIn(f"md5={md5}", output)
        self.assertEqual(f"{md5}  {package.name}\n", (self.work / "out" / f"{package.name}.md5").read_text())
        notes = (self.work / "out" / "release-notes.md").read_text()
        self.assertIn("First", notes)
        self.assertNotIn("Older", notes)
        self.assertIn("https://underdoux.github.io/JumpStart/manifest.json", notes)
        self.assertIn(md5, notes)

    def test_same_inputs_give_the_same_checksum(self) -> None:
        self.assertEqual(0, self.package("a")[0])
        self.assertEqual(0, self.package("b")[0])
        first = (self.work / "a" / "jumpstart_0.1.0.0.zip").read_bytes()
        second = (self.work / "b" / "jumpstart_0.1.0.0.zip").read_bytes()
        self.assertEqual(first, second)

    def test_tag_must_match_the_version(self) -> None:
        code, output = self.package("out", "--tag", "v0.2.0")
        self.assertEqual(1, code)
        self.assertIn("does not match", output)

    def test_release_needs_a_changelog_entry_but_a_dry_run_uses_unreleased(self) -> None:
        (self.repo / "CHANGELOG.md").write_text("# Changelog\n\n## [Unreleased]\n\n- Coming soon.\n", encoding="utf-8")
        code, output = self.package()
        self.assertEqual(1, code)
        self.assertIn("no '## [0.1.0]' entry", output)
        code, output = self.package("dry", "--dry-run")
        self.assertEqual(0, code, output)
        self.assertIn("Coming soon.", (self.work / "dry" / "meta.json").read_text())

    def test_version_must_be_the_newest_released_entry(self) -> None:
        text = CHANGELOG_RELEASED.replace("## [0.1.0] - 2026-12-18", "## [0.1.1] - 2026-12-20\n\n- Newer.\n\n## [0.1.0] - 2026-12-18")
        (self.repo / "CHANGELOG.md").write_text(text, encoding="utf-8")
        code, output = self.package()
        self.assertEqual(1, code)
        self.assertIn("not the newest released entry", output)

    def test_missing_dll_stops_the_package(self) -> None:
        (self.binaries / "JumpStart.dll").unlink()
        code, output = self.package()
        self.assertEqual(1, code)
        self.assertIn("was not built", output)

    def test_manifest_gets_one_entry_per_version_and_never_replaces_one(self) -> None:
        self.assertEqual(0, self.package()[0])
        meta = self.work / "out" / "meta.json"
        manifest = self.work / "site" / "manifest.json"
        manifest.parent.mkdir()
        url = "https://github.com/underdoux/JumpStart/releases/download/v0.1.0/jumpstart_0.1.0.0.zip"
        args = ["manifest", "--root", str(self.repo), "--manifest", str(manifest), "--meta", str(meta), "--checksum", "0" * 32, "--source-url", url]

        code, output = self.run_tool(*args)
        self.assertEqual(0, code, output)
        plugins = json.loads(manifest.read_text())
        self.assertEqual(1, len(plugins))
        plugin = plugins[0]
        self.assertEqual(["guid", "name", "description", "overview", "owner", "category", "imageUrl", "versions"], list(plugin))
        self.assertEqual("Jump Start", plugin["name"])
        version = plugin["versions"][0]
        self.assertEqual(
            {"version": "0.1.0.0", "changelog": "Added\n- First release with docs.", "targetAbi": "12.0.0.0",
             "sourceUrl": url, "checksum": "0" * 32, "timestamp": TIMESTAMP},
            version)

        code, output = self.run_tool(*args)
        self.assertEqual(1, code)
        self.assertIn("never replaced", output)
        self.assertEqual(1, len(json.loads(manifest.read_text())[0]["versions"]))

    def test_manifest_keeps_older_versions_and_other_plugins(self) -> None:
        self.assertEqual(0, self.package()[0])
        manifest = self.work / "manifest.json"
        manifest.write_text(json.dumps([
            {"guid": "other", "name": "Other", "versions": []},
            {"guid": "869d2f4b-0e87-4de9-b59b-4c4c1fa12ca2", "name": "Old name", "versions": [{"version": "0.0.9.0"}]},
        ]), encoding="utf-8")
        code, output = self.run_tool(
            "manifest", "--root", str(self.repo), "--manifest", str(manifest), "--meta", str(self.work / "out" / "meta.json"),
            "--checksum", "a" * 32, "--source-url", "https://github.com/underdoux/JumpStart/releases/download/v0.1.0/x.zip")
        self.assertEqual(0, code, output)
        plugins = json.loads(manifest.read_text())
        self.assertEqual("Other", plugins[0]["name"])
        self.assertEqual(["0.1.0.0", "0.0.9.0"], [v["version"] for v in plugins[1]["versions"]])
        self.assertEqual("Jump Start", plugins[1]["name"])

    def test_manifest_refuses_a_bad_checksum_or_a_foreign_download(self) -> None:
        self.assertEqual(0, self.package()[0])
        common = ["manifest", "--root", str(self.repo), "--manifest", str(self.work / "m.json"), "--meta", str(self.work / "out" / "meta.json")]
        code, output = self.run_tool(*common, "--checksum", "XYZ", "--source-url", "https://github.com/underdoux/JumpStart/releases/download/v0.1.0/x.zip")
        self.assertEqual(1, code)
        self.assertIn("MD5", output)
        code, output = self.run_tool(*common, "--checksum", "a" * 32, "--source-url", "https://example.org/x.zip")
        self.assertEqual(1, code)
        self.assertIn("sourceUrl", output)
        self.assertFalse((self.work / "m.json").exists())

    def test_verify_compares_the_md5_and_the_layout(self) -> None:
        self.assertEqual(0, self.package()[0])
        package = self.work / "out" / "jumpstart_0.1.0.0.zip"
        md5 = hashlib.md5(package.read_bytes()).hexdigest()
        self.assertEqual(0, self.run_tool("verify", "--zip", str(package), "--md5", md5)[0])
        code, output = self.run_tool("verify", "--zip", str(package), "--md5", "0" * 32)
        self.assertEqual(1, code)
        self.assertIn("expected", output)

    def test_build_yaml_of_the_repository_reads(self) -> None:
        config = release_tools.read_build_yaml(ROOT / "build.yaml")
        self.assertEqual(["JumpStart.dll"], config["artifacts"])
        self.assertIn("journaled media organizer", config["description"])
        self.assertNotIn("\n", config["description"])


if __name__ == "__main__":
    unittest.main()
