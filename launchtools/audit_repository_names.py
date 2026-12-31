#!/usr/bin/env python3
"""Reject references to retired repository-owned paths after the naming migration."""

from __future__ import annotations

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


def tracked_entries() -> list[tuple[str, str, int]]:
    """Return paths and object IDs from the Git index, including staged content."""
    result = subprocess.run(
        ["git", "ls-files", "--stage", "-z"],
        cwd=ROOT,
        check=True,
        stdout=subprocess.PIPE,
    )
    entries: list[tuple[str, str, int]] = []
    for record in result.stdout.split(b"\\0"):
        if not record:
            continue
        metadata, raw_path = record.split(b"\\t", 1)
        _mode, object_id, stage = metadata.split()
        entries.append((raw_path.decode("utf-8"), object_id.decode("ascii"), int(stage)))
    return entries


def read_index_blobs(entries: list[tuple[str, str, int]]) -> list[tuple[str, bytes]]:
    """Read exact indexed Git blobs in one process, without following worktree symlinks."""
    object_ids = [object_id for _path, object_id, stage in entries if stage == 0]
    if not object_ids:
        return []
    result = subprocess.run(
        ["git", "cat-file", "--batch"],
        cwd=ROOT,
        input=("".join(f"{object_id}\\n" for object_id in object_ids)).encode("ascii"),
        check=True,
        stdout=subprocess.PIPE,
    )
    output = result.stdout
    offset = 0
    blobs: list[tuple[str, bytes]] = []
    for path, object_id, stage in entries:
        if stage != 0:
            continue
        header_end = output.find(b"\\n", offset)
        if header_end < 0:
            raise RuntimeError(f"truncated git cat-file header for {path}")
        header = output[offset:header_end].split()
        if len(header) != 3 or header[0].decode("ascii") != object_id or header[1] != b"blob":
            raise RuntimeError(f"unexpected Git object returned for {path}")
        size = int(header[2])
        content_start = header_end + 1
        content_end = content_start + size
        if content_end >= len(output) or output[content_end:content_end + 1] != b"\\n":
            raise RuntimeError(f"truncated Git blob for {path}")
        blobs.append((path, output[content_start:content_end]))
        offset = content_end + 1
    return blobs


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

    if b"\\0" in data:
        return None
    try:
        return data.decode("utf-8")
    except UnicodeDecodeError:
        return None


def main() -> int:
    failures: list[str] = []
    entries = tracked_entries()
    paths = [path for path, _object_id, _stage in entries]

    for _path, _object_id, stage in entries:
        if stage != 0:
            failures.append(f"unmerged Git index entry (stage {stage})")

    for retired in RETIRED_REFERENCES:
        for path in paths:
            if path == retired or path.startswith(retired):
                failures.append(f"retired tracked path: {path}")

    try:
        blobs = read_index_blobs(entries)
    except (OSError, RuntimeError, subprocess.CalledProcessError) as error:
        print(f"Repository naming audit could not read Git index: {error}")
        return 2

    for relative_path, data in blobs:
        if relative_path in HISTORICAL_ALLOWLIST:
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

    print(f"Repository naming audit passed ({len(paths)} indexed files checked).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
