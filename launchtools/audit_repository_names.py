#!/usr/bin/env python3
"""Reject references to retired repository-owned paths after the naming migration."""

from __future__ import annotations

import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HISTORICAL_ALLOWLIST = {"docs/IDENTIFIER_MIGRATION.md"}

# Split tokens so this guard does not match its own source.
RETIRED_REFERENCES = (
    "SwarmUI" + ".sln",
    "src/" + "SwarmUI.csproj",
    "src\\" + "SwarmUI.csproj",
    "SwarmUITests" + "/",
    "SwarmUITests" + "\\",
    "SwarmUITests" + ".csproj",
    "namespace " + "SwarmUITests" + ";",
    "SwarmUITest" + ".cs",
    "SwarmUIDesktop" + "View",
)


def tracked_paths() -> list[str]:
    result = subprocess.run(
        ["git", "ls-files", "-z"],
        cwd=ROOT,
        check=True,
        stdout=subprocess.PIPE,
    )
    return [path.decode("utf-8") for path in result.stdout.split(b"\0") if path]


def decode_text(data: bytes) -> str | None:
    """Decode supported text encodings while leaving binary assets untouched."""
    for marker, encoding in (
        (bytes.fromhex("fffe0000"), "utf-32"),
        (bytes.fromhex("0000feff"), "utf-32"),
        (bytes.fromhex("fffe"), "utf-16"),
        (bytes.fromhex("feff"), "utf-16"),
        (bytes.fromhex("efbbbf"), "utf-8-sig"),
    ):
        if data.startswith(marker):
            try:
                return data.decode(encoding)
            except UnicodeDecodeError:
                return None

    if b"\0" in data:
        return None
    try:
        return data.decode("utf-8")
    except UnicodeDecodeError:
        return None


def read_tracked_content(file_path: Path) -> bytes:
    """Read the tracked object represented by a worktree path without following symlinks."""
    if file_path.is_symlink():
        # Git stores a symlink's target as the blob content. Inspect that text,
        # not the contents of the file the link happens to resolve to.
        return os.readlink(file_path).encode("utf-8")
    return file_path.read_bytes()


def main() -> int:
    failures: list[str] = []
    paths = tracked_paths()

    for retired in RETIRED_REFERENCES:
        for path in paths:
            if path == retired or path.startswith(retired):
                failures.append(f"retired tracked path: {path}")

    for relative_path in paths:
        if relative_path in HISTORICAL_ALLOWLIST:
            continue
        file_path = ROOT / relative_path
        try:
            data = read_tracked_content(file_path)
        except OSError as error:
            failures.append(f"cannot read tracked file {relative_path}: {error}")
            continue
        content = decode_text(data)
        if content is None:
            continue
        for retired in RETIRED_REFERENCES:
            if retired in content:
                failures.append(f"{relative_path}: stale reference {retired!r}")

    if failures:
        print("Repository naming audit failed:")
        for failure in sorted(set(failures)):
            print(f" - {failure}")
        return 1

    print(f"Repository naming audit passed ({len(paths)} tracked files checked).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
