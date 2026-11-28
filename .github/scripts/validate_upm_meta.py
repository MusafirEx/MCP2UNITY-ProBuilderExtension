#!/usr/bin/env python3
"""Preflight Unity Git UPM packages for missing/invalid .meta files.

Run BEFORE committing a new asset or folder:
    python3 .github/scripts/validate_upm_meta.py

GitHub Actions runs the same check on every main push and pull request.
Dot-prefixed paths (.github/, .gitignore, etc.) are ignored by Unity.
"""
from __future__ import annotations

import re
import subprocess
import sys
from pathlib import Path, PurePosixPath

REPO = Path(__file__).resolve().parents[2]
GUID_PATTERN = re.compile(r"(?m)^guid:\s*([0-9a-fA-F]{32})\s*$")
FOLDER_PATTERN = re.compile(r"(?m)^folderAsset:\s*yes\s*$")


def unity_imports(path: str) -> bool:
    """Unity ignores files and folders whose names start with a dot."""
    parts = PurePosixPath(path).parts
    return bool(parts) and all(not part.startswith(".") for part in parts)


def tracked_files() -> set[str]:
    output = subprocess.check_output(
        ["git", "ls-files", "--cached", "-z"], cwd=REPO
    )
    return {p for p in output.decode("utf-8").split("\0") if p}


def run() -> int:
    tracked = tracked_files()
    assets = {p for p in tracked if unity_imports(p) and not p.endswith(".meta")}
    metas = {p for p in tracked if unity_imports(p) and p.endswith(".meta")}
    directories: set[str] = set()
    for path in assets:
        for parent in PurePosixPath(path).parents:
            if str(parent) != ".":
                directories.add(str(parent))

    problems: list[str] = []

    for asset in sorted(assets):
        expected = asset + ".meta"
        if expected not in metas:
            problems.append(f"MISSING FILE META: {expected} (asset: {asset})")

    for directory in sorted(directories):
        expected = directory + ".meta"
        if expected not in metas:
            problems.append(f"MISSING FOLDER META: {expected} (folder: {directory})")

    # Check that the same GUID is never assigned to two Unity importers.
    seen_guids: dict[str, str] = {}
    for meta in sorted(metas):
        path = REPO / meta
        if not path.is_file():
            problems.append(f"MISSING TRACKED FILE: {meta}")
            continue
        try:
            contents = path.read_text(encoding="utf-8-sig")
        except (OSError, UnicodeError) as exc:
            problems.append(f"CANNOT READ: {meta}: {exc}")
            continue

        matches = GUID_PATTERN.findall(contents)
        if len(matches) != 1:
            problems.append(f"INVALID GUID: {meta} must declare exactly one 32-hex GUID")
        else:
            guid = matches[0].lower()
            previous = seen_guids.get(guid)
            if previous is not None:
                problems.append(f"DUPLICATE GUID: {guid} ({previous}, {meta})")
            seen_guids[guid] = meta

        if not contents.lstrip().startswith("fileFormatVersion: 2"):
            problems.append(f"INVALID META FORMAT: {meta} needs fileFormatVersion: 2")

        target = meta[:-5]  # remove '.meta'
        if target in directories and not FOLDER_PATTERN.search(contents):
            problems.append(f"FOLDER META MISSING folderAsset: yes: {meta}")
        if target not in directories and target not in assets:
            problems.append(f"ORPHAN META: {meta} has no matching tracked asset or folder")

    if problems:
        print("UNITY UPM .META PREFLIGHT FAILED")
        for problem in problems:
            print(" - " + problem)
        print("\nAdd matching .meta files with unique GUIDs before publishing to main.")
        return 1

    print(
        "UNITY UPM .META PREFLIGHT PASSED: "
        f"{len(assets)} imported files; {len(directories)} folders; "
        f"{len(seen_guids)} unique tracked meta GUIDs."
    )
    return 0


if __name__ == "__main__":
    sys.exit(run())
