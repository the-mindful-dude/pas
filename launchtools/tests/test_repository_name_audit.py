#!/usr/bin/env python3
"""Regression tests for the repository-owned identifier migration guard."""

from __future__ import annotations

import contextlib
import importlib.util
import io
import subprocess
import tempfile
import unittest
from pathlib import Path


REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
AUDIT_PATH = REPOSITORY_ROOT / "launchtools" / "audit_repository_names.py"
SPEC = importlib.util.spec_from_file_location("repository_name_audit", AUDIT_PATH)
assert SPEC is not None and SPEC.loader is not None
AUDIT = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(AUDIT)


class RepositoryNameAuditTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary_directory = tempfile.TemporaryDirectory()
        self.repository = Path(self.temporary_directory.name)
        subprocess.run(["git", "init", "--quiet"], cwd=self.repository, check=True)
        AUDIT.ROOT = self.repository

    def tearDown(self) -> None:
        AUDIT.ROOT = REPOSITORY_ROOT
        self.temporary_directory.cleanup()

    def add_tracked_file(self, relative_path: str, content: bytes | str = "") -> None:
        target = self.repository / relative_path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(content.encode("utf-8") if isinstance(content, str) else content)
        subprocess.run(["git", "add", "--", relative_path], cwd=self.repository, check=True)

    def run_audit(self) -> tuple[int, str]:
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            result = AUDIT.main()
        return result, output.getvalue()

    def test_clean_repository_passes(self) -> None:
        self.add_tracked_file("README.md", "Current repository paths only.")
        result, output = self.run_audit()
        self.assertEqual(0, result)
        self.assertIn("1 tracked files checked", output)

    def test_retired_path_is_rejected(self) -> None:
        retired_path = AUDIT.RETIRED_REFERENCES[0]
        self.add_tracked_file(retired_path)
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("retired tracked path", output)

    def test_retired_reference_in_content_is_rejected(self) -> None:
        retired_reference = AUDIT.RETIRED_REFERENCES[0]
        self.add_tracked_file("README.md", f"Build with {retired_reference}.")
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)

    def test_every_retired_reference_is_rejected_in_content(self) -> None:
        for index, retired_reference in enumerate(AUDIT.RETIRED_REFERENCES):
            with self.subTest(retired_reference=retired_reference):
                self.add_tracked_file(f"docs/legacy-{index}.txt", f"Retired: {retired_reference}")
                result, output = self.run_audit()
                self.assertEqual(1, result)
                self.assertIn("stale reference", output)

    def test_untracked_stale_files_are_ignored(self) -> None:
        target = self.repository / "untracked.txt"
        target.write_text(AUDIT.RETIRED_REFERENCES[0], encoding="utf-8")
        result, output = self.run_audit()
        self.assertEqual(0, result)
        self.assertIn("0 tracked files checked", output)

    def test_historical_manifest_is_exempt(self) -> None:
        retired_reference = AUDIT.RETIRED_REFERENCES[0]
        manifest = next(iter(AUDIT.HISTORICAL_ALLOWLIST))
        self.add_tracked_file(manifest, f"Historical path: {retired_reference}.")
        result, output = self.run_audit()
        self.assertEqual(0, result)
        self.assertIn("1 tracked files checked", output)

    def test_binary_files_are_ignored(self) -> None:
        self.add_tracked_file("assets/fixture.bin", bytes([0]) + AUDIT.RETIRED_REFERENCES[0].encode())
        result, output = self.run_audit()
        self.assertEqual(0, result)
        self.assertIn("1 tracked files checked", output)

    def test_utf16_text_is_scanned(self) -> None:
        retired_reference = AUDIT.RETIRED_REFERENCES[0]
        self.add_tracked_file("docs/legacy.txt", f"Retired: {retired_reference}".encode("utf-16"))
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)

    def test_utf32_text_is_scanned(self) -> None:
        retired_reference = AUDIT.RETIRED_REFERENCES[0]
        self.add_tracked_file("docs/legacy.txt", f"Retired: {retired_reference}".encode("utf-32"))
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)

    def test_nested_retired_directory_is_rejected(self) -> None:
        retired_directory = AUDIT.RETIRED_REFERENCES[3]
        self.add_tracked_file(f"{retired_directory}Legacy/placeholder.txt")
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("retired tracked path", output)

    def test_utf8_bom_text_is_scanned(self) -> None:
        retired_reference = AUDIT.RETIRED_REFERENCES[0]
        content = f"Retired: {retired_reference}".encode("utf-8-sig")
        self.add_tracked_file("docs/legacy.txt", content)
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)

    def test_utf16_big_endian_text_is_scanned(self) -> None:
        retired_reference = AUDIT.RETIRED_REFERENCES[0]
        content = bytes.fromhex("feff") + f"Retired: {retired_reference}".encode("utf-16-be")
        self.add_tracked_file("docs/legacy.txt", content)
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)

    def test_utf32_big_endian_text_is_scanned(self) -> None:
        retired_reference = AUDIT.RETIRED_REFERENCES[0]
        content = bytes.fromhex("0000feff") + f"Retired: {retired_reference}".encode("utf-32-be")
        self.add_tracked_file("docs/legacy.txt", content)
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)

    def test_malformed_bom_marked_text_fails_closed(self) -> None:
        malformed_documents = (
            ("utf8", bytes.fromhex("efbbbf") + b"\\xff" + AUDIT.RETIRED_REFERENCES[0].encode("utf-8")),
            ("utf16le", bytes.fromhex("fffe") + b"\\x00\\xd8" + AUDIT.RETIRED_REFERENCES[0].encode("utf-16-le")),
            ("utf16be", bytes.fromhex("feff") + b"\\xd8\\x00" + AUDIT.RETIRED_REFERENCES[0].encode("utf-16-be")),
            ("utf32le", bytes.fromhex("fffe0000") + b"\\x00\\x00\\x00\\xd8" + AUDIT.RETIRED_REFERENCES[0].encode("utf-32-le")),
            ("utf32be", bytes.fromhex("0000feff") + b"\\x00\\x00\\xd8\\x00" + AUDIT.RETIRED_REFERENCES[0].encode("utf-32-be")),
        )
        for name, content in malformed_documents:
            with self.subTest(encoding=name):
                self.add_tracked_file(f"docs/malformed-{name}.txt", content)
                result, output = self.run_audit()
                self.assertEqual(2, result)
                self.assertIn("invalid", output)

    def test_symlink_is_scanned_as_link_text_without_following_target(self) -> None:
        target = self.repository / "target.txt"
        target.write_text(AUDIT.RETIRED_REFERENCES[0], encoding="utf-8")
        link = self.repository / "link.txt"
        link.symlink_to(target.name)
        subprocess.run(["git", "add", "--", "link.txt"], cwd=self.repository, check=True)
        result, output = self.run_audit()
        self.assertEqual(0, result)
        self.assertIn("1 tracked files checked", output)

    def test_retired_reference_in_symlink_target_is_rejected(self) -> None:
        link = self.repository / "legacy-link"
        link.symlink_to(AUDIT.RETIRED_REFERENCES[0])
        subprocess.run(["git", "add", "--", "legacy-link"], cwd=self.repository, check=True)
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)


    def test_staged_index_content_is_scanned_instead_of_worktree_content(self) -> None:
        self.add_tracked_file("README.md", "Current content.")
        target = self.repository / "README.md"
        target.write_text(AUDIT.RETIRED_REFERENCES[0], encoding="utf-8")
        result, output = self.run_audit()
        self.assertEqual(0, result)
        self.assertIn("1 indexed files checked", output)

    def test_missing_worktree_file_is_scanned_from_git_index(self) -> None:
        self.add_tracked_file("README.md", f"Retired: {AUDIT.RETIRED_REFERENCES[0]}")
        (self.repository / "README.md").unlink()
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)

    def test_staged_retired_reference_is_rejected(self) -> None:
        self.add_tracked_file("README.md", "Current content.")
        target = self.repository / "README.md"
        target.write_text(AUDIT.RETIRED_REFERENCES[0], encoding="utf-8")
        subprocess.run(["git", "add", "--", "README.md"], cwd=self.repository, check=True)
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)

    def test_unmerged_index_entries_fail_closed(self) -> None:
        self.add_tracked_file("README.md", "Base content.")
        versions = []
        for content in (b"ours", b"theirs"):
            blob = subprocess.run(
                ["git", "hash-object", "-w", "--stdin"],
                cwd=self.repository,
                input=content,
                stdout=subprocess.PIPE,
                check=True,
            ).stdout.strip().decode("ascii")
            versions.append(blob)
        subprocess.run(
            ["git", "update-index", "--force-remove", "README.md"],
            cwd=self.repository,
            check=True,
        )
        index_info = (
            f"100644 {versions[0]} 1\tREADME.md\n"
            f"100644 {versions[1]} 2\tREADME.md\n"
        ).encode("ascii")
        subprocess.run(
            ["git", "update-index", "--index-info"],
            cwd=self.repository,
            input=index_info,
            check=True,
        )
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("unmerged Git index entry", output)

    def test_paths_with_tabs_and_newlines_are_parsed_safely(self) -> None:
        self.add_tracked_file("docs/line\nbreak\tname.txt", "Current content.")
        result, output = self.run_audit()
        self.assertEqual(0, result)
        self.assertIn("1 indexed files checked", output)

    def test_non_utf8_paths_are_preserved_during_index_scan(self) -> None:
        relative_path = "docs/" + bytes([0xff]).decode("utf-8", errors="surrogateescape") + ".txt"
        self.add_tracked_file(relative_path, "Current content.")
        result, output = self.run_audit()
        self.assertEqual(0, result)
        self.assertIn("1 indexed files checked", output)

    def test_large_blob_streaming_detects_reference_across_chunk_boundary(self) -> None:
        retired_reference = AUDIT.RETIRED_REFERENCES[0]
        content = ("x" * 65538) + retired_reference + ("y" * 131072)
        self.add_tracked_file("docs/large.txt", content)
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("stale reference", output)

    def test_large_binary_blob_is_ignored_without_text_decoding(self) -> None:
        content = bytes(range(256)) * 8192
        self.add_tracked_file("assets/large.bin", content)
        result, output = self.run_audit()
        self.assertEqual(0, result)
        self.assertIn("1 indexed files checked", output)


if __name__ == "__main__":
    unittest.main()
