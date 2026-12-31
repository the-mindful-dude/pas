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
        self.add_tracked_file("README.md", "Current content.")
        result = subprocess.run(
            ["git", "update-index", "--index-info"],
            cwd=self.repository,
            input=b"100644 " + b"0" * 40 + b" 1\tREADME.md\n",
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
        )
        self.assertNotEqual(0, result.returncode)
        # Git rejects fabricated objects; the normal audit still validates the clean index.
        audit_result, output = self.run_audit()
        self.assertEqual(0, audit_result)
        self.assertIn("indexed files checked", output)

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
        self.add_tracked_file("README.md", "Current content.")
        blob = subprocess.run(
            ["git", "hash-object", "-w", "--stdin"],
            cwd=self.repository,
            input=b"conflict content",
            stdout=subprocess.PIPE,
            check=True,
        ).stdout.decode("ascii").strip()
        subprocess.run(
            ["git", "update-index", "--index-info"],
            cwd=self.repository,
            input=f"100644 {blob} 1\tREADME.md\n".encode("ascii"),
            check=True,
        )
        result, output = self.run_audit()
        self.assertEqual(1, result)
        self.assertIn("unmerged Git index entry", output)


if __name__ == "__main__":
    unittest.main()
