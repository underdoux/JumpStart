#!/usr/bin/env python3
"""Reads `dotnet list package --vulnerable --include-transitive --format json` output.

Fails on a High or Critical advisory, or when the listing reports a problem (for example, a
vulnerability source it could not reach), so a missing answer never reads as "no known issues".
Low and Moderate advisories are printed as warnings. Passing means "no known issues found",
not "secure".
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

BLOCKING = {"high", "critical"}


def findings(report: dict) -> tuple[list[str], list[str], list[str]]:
    """Returns (blocking, warnings, problems) lines."""
    blocking: list[str] = []
    warnings: list[str] = []
    problems = [str(p.get("text", p)) for p in report.get("problems", [])]
    projects = report.get("projects")
    if not isinstance(projects, list) or not projects:
        problems.append("the listing has no projects")
        return blocking, warnings, problems
    for project in projects:
        problems.extend(str(p.get("text", p)) for p in project.get("problems", []))
        name = Path(project.get("path", "?")).name
        for framework in project.get("frameworks", []):
            for kind in ("topLevelPackages", "transitivePackages"):
                for package in framework.get(kind, []):
                    for advisory in package.get("vulnerabilities", []):
                        severity = str(advisory.get("severity", "unknown"))
                        line = (f"{name} ({framework.get('framework', '?')}): {package.get('id')} "
                                f"{package.get('resolvedVersion')} has a {severity} advisory: {advisory.get('advisoryurl', '')}")
                        (blocking if severity.lower() in BLOCKING else warnings).append(line)
    return blocking, warnings, problems


def main(argv: list[str]) -> int:
    if len(argv) != 1:
        print("usage: check_vulnerable_packages.py vulnerable.json", file=sys.stderr)
        return 2
    try:
        report = json.loads(Path(argv[0]).read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        print(f"::error::could not read the package listing: {error}")
        return 1
    blocking, warnings, problems = findings(report)
    for line in warnings:
        print(f"::warning::{line}")
    for line in problems:
        print(f"::error::The vulnerability listing reported a problem: {line}")
    for line in blocking:
        print(f"::error::{line}")
    if blocking or problems:
        return 1
    print("No known High or Critical vulnerabilities found." if not warnings else "No known High or Critical vulnerabilities found; see the warnings above.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
