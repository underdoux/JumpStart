#!/usr/bin/env python3
"""Tests for scripts/check_vulnerable_packages.py."""

from __future__ import annotations

import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path

import check_vulnerable_packages as checker


def listing(*packages: dict, problems: list | None = None) -> dict:
    report = {"version": 1, "projects": [
        {"path": "/src/JumpStart/JumpStart.csproj", "frameworks": [
            {"framework": "net10.0", "topLevelPackages": list(packages), "transitivePackages": []}]},
        {"path": "/tests/JumpStart.Tests.csproj"},
    ]}
    if problems is not None:
        report["problems"] = problems
    return report


def package(severity: str) -> dict:
    return {"id": "Some.Package", "resolvedVersion": "1.0.0",
            "vulnerabilities": [{"severity": severity, "advisoryurl": "https://github.com/advisories/GHSA-test"}]}


class CheckVulnerablePackagesTests(unittest.TestCase):
    def run_check(self, report: dict) -> tuple[int, str]:
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "vulnerable.json"
            path.write_text(json.dumps(report), encoding="utf-8")
            output = io.StringIO()
            with contextlib.redirect_stdout(output):
                code = checker.main([str(path)])
        return code, output.getvalue()

    def test_clean_listing_passes(self) -> None:
        code, output = self.run_check(listing())
        self.assertEqual(0, code)
        self.assertIn("No known High or Critical", output)

    def test_high_and_critical_fail(self) -> None:
        for severity in ("High", "Critical"):
            code, output = self.run_check(listing(package(severity)))
            self.assertEqual(1, code, severity)
            self.assertIn("::error::JumpStart.csproj (net10.0): Some.Package 1.0.0", output)

    def test_moderate_only_warns(self) -> None:
        code, output = self.run_check(listing(package("Moderate")))
        self.assertEqual(0, code)
        self.assertIn("::warning::", output)

    def test_a_reported_problem_fails(self) -> None:
        code, output = self.run_check(listing(problems=[{"text": "Unable to load the vulnerability data", "level": "error"}]))
        self.assertEqual(1, code)
        self.assertIn("Unable to load", output)

    def test_an_empty_listing_fails(self) -> None:
        code, output = self.run_check({"version": 1})
        self.assertEqual(1, code)
        self.assertIn("no projects", output)

    def test_unreadable_listing_fails(self) -> None:
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            self.assertEqual(1, checker.main(["/nonexistent/vulnerable.json"]))


if __name__ == "__main__":
    unittest.main()
