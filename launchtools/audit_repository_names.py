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
    for record in result.stdout.split(b"\0"):
        if not record:
            continue
        metadata, raw_path = record.split(b"\t", 1)
        _mode, object_id, stage = metadata.split()
        entries.append((raw_path.decode("utf-8", errors="surrogateescape"), object_id.decode("ascii"), int(stage)))
    return entries


def scan_index_blobs(entries: list[tuple[str, str, int]]) -> list[str]:
    """Scan indexed blobs incrementally so large media files do not exhaust memory."""
    object_ids = [object_id for _path, object_id, stage in entries if stage == 0]
    if not object_ids:
        return []

    process = subprocess.Popen(
        ["git", "cat-file", "--batch"],
        cwd=ROOT,
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    )
    assert process.stdin is not None
    assert process.stdout is not None
    assert process.stderr is not None
    try:
        process.stdin.write(("".join(f"{object_id}\n" for object_id in object_ids)).encode("ascii"))
        process.stdin.close()
    except BrokenPipeError:
        process.wait()
        raise RuntimeError("git cat-file terminated before accepting the index object list")

    failures: list[str] = []
    tokens = tuple(token for token in RETIRED_REFERENCES)
    tail_length = max(map(len, tokens)) - 1

    for path, object_id, stage in entries:
        if stage != 0:
            continue
        header = process.stdout.readline()
        fields = header.rstrip(b"\n").split()
        if len(fields) != 3 or fields[0].decode("ascii") != object_id or fields[1] != b"blob":
            raise RuntimeError(f"unexpected Git object returned for {path}")
        remaining = int(fields[2])

        prefix_size = min(4, remaining)
        prefix = process.stdout.read(prefix_size)
        if len(prefix) != prefix_size:
            raise RuntimeError(f"truncated Git blob for {path}")

        encoding = "utf-8"
        skip = 0
        binary = False
        if prefix.startswith(bytes.fromhex("fffe0000")):
            encoding, skip = "utf-32-le", 4
        elif prefix.startswith(bytes.fromhex("0000feff")):
            encoding, skip = "utf-32-be", 4
        elif prefix.startswith(bytes.fromhex("fffe")):
            encoding, skip = "utf-16-le", 2
        elif prefix.startswith(bytes.fromhex("feff")):
            encoding, skip = "utf-16-be", 2
        elif prefix.startswith(bytes.fromhex("efbbbf")):
            encoding, skip = "utf-8", 3
        elif b"\0" in prefix:
            binary = True

        has_text_bom = skip > 0
        decoder = None
        if not binary:
            import codecs
            decoder = codecs.getincrementaldecoder(encoding)(errors="strict")

        found: set[str] = set()
        tail = ""
        invalid_text = False

        def inspect_chunk(chunk: bytes, final: bool = False) -> None:
            nonlocal tail, invalid_text
            if decoder is None or invalid_text:
                return
            try:
                decoded = decoder.decode(chunk, final=final)
            except UnicodeDecodeError:
                invalid_text = True
                return
            window = tail + decoded
            for token in tokens:
                if token in window:
                    found.add(token)
            tail = window[-tail_length:] if tail_length else ""

        inspect_chunk(prefix[skip:])
        remaining -= prefix_size
        while remaining:
            chunk = process.stdout.read(min(65536, remaining))
            if not chunk:
                raise RuntimeError(f"truncated Git blob for {path}")
            inspect_chunk(chunk)
            remaining -= len(chunk)
        inspect_chunk(b"", final=True)

        if process.stdout.read(1) != b"\n":
            raise RuntimeError(f"missing Git blob separator after {path}")
        if invalid_text and has_text_bom:
            raise RuntimeError(f"invalid {encoding} text encoding in {path}")
        if path not in HISTORICAL_ALLOWLIST:
            failures.extend(f"{path}: stale reference {token!r}" for token in found)

    stderr = process.stderr.read()
    return_code = process.wait()
    if return_code:
        raise RuntimeError(f"git cat-file failed: {stderr.decode('utf-8', errors='replace')}")
    return failures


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
        failures.extend(scan_index_blobs(entries))
    except (OSError, RuntimeError, subprocess.CalledProcessError) as error:
        print(f"Repository naming audit could not read Git index: {error}")
        return 2

    if failures:
        print("Repository naming audit failed:")
        for failure in sorted(set(failures)):
            print(f" - {failure}")
        return 1

    print(f"Repository naming audit passed ({len(paths)} indexed files checked).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
