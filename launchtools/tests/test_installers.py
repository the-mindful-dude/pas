from __future__ import annotations

import os
import subprocess
import tempfile
import unittest
from pathlib import Path


REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
LINUX_INSTALLER = REPOSITORY_ROOT / "launchtools" / "install-linux.sh"
WINDOWS_INSTALLER = REPOSITORY_ROOT / "launchtools" / "install-windows.bat"
EXPECTED_REPOSITORY = "https://github.com/the-mindful-dude/pas.git"


class InstallerBootstrapTests(unittest.TestCase):
    def test_linux_installer_clones_pas_dev_and_forwards_arguments(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            tools = root / "bin"
            installer_dir = root / "launchtools"
            tools.mkdir()
            installer_dir.mkdir()
            installer = installer_dir / "install-linux.sh"
            installer.write_bytes(LINUX_INSTALLER.read_bytes())
            installer.chmod(0o755)

            log = root / "installer.log"
            git_stub = tools / "git"
            git_stub.write_text(
                """#!/usr/bin/env python3
import os
import sys
from pathlib import Path

args = sys.argv[1:]
Path(os.environ["PAS_INSTALL_CLONE_ARGS_LOG"]).write_text("\\n".join(args))
destination = Path(args[-1])
(destination / "launchtools").mkdir(parents=True)
dotnet = destination / "launchtools" / "linux-dotnet-install.sh"
dotnet.write_text(
    "#!/usr/bin/env bash\\nprintf 'DOTNET_INSTALL:%s\\\\n' \\"$1\\" >> \\"$PAS_INSTALL_TEST_LOG\\"\\n"
)
launcher = destination / "launch-linux.sh"
launcher.write_text(
    "#!/usr/bin/env bash\\nprintf 'LAUNCH_ARGS:%s\\\\n' \\"$*\\" >> \\"$PAS_INSTALL_TEST_LOG\\"\\n"
)
dotnet.chmod(0o755)
launcher.chmod(0o755)
""",
                encoding="utf-8",
            )
            git_stub.chmod(0o755)

            environment = os.environ.copy()
            environment["PATH"] = f"{tools}{os.pathsep}{environment['PATH']}"
            environment["PAS_INSTALL_TEST_LOG"] = str(log)
            clone_args_log = root / "clone-args.log"
            environment["PAS_INSTALL_CLONE_ARGS_LOG"] = str(clone_args_log)
            result = subprocess.run(
                ["bash", str(installer), "--launch_mode", "webinstall", "--port", "7801"],
                cwd=root,
                env=environment,
                capture_output=True,
                text=True,
                check=False,
            )

            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            clone_args = clone_args_log.read_text(encoding="utf-8").splitlines()
            self.assertEqual(clone_args[:3], ["clone", "--branch", "dev"])
            self.assertEqual(clone_args[3], EXPECTED_REPOSITORY)
            self.assertEqual(clone_args[4], str(installer_dir / "PAS"))
            log_content = log.read_text(encoding="utf-8")
            self.assertIn("DOTNET_INSTALL:", log_content)
            self.assertIn("LAUNCH_ARGS:--launch_mode webinstall --port 7801", log_content)

    def test_linux_installer_rejects_existing_destination_before_clone(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            tools = root / "bin"
            installer_dir = root / "launchtools"
            tools.mkdir()
            installer_dir.mkdir()
            installer = installer_dir / "install-linux.sh"
            installer.write_bytes(LINUX_INSTALLER.read_bytes())
            installer.chmod(0o755)
            (installer_dir / "PAS").mkdir()

            marker = root / "git-was-called"
            git_stub = tools / "git"
            git_stub.write_text(
                f"#!/usr/bin/env bash\\ntouch '{marker}'\\n",
                encoding="utf-8",
            )
            git_stub.chmod(0o755)
            environment = os.environ.copy()
            environment["PATH"] = f"{tools}{os.pathsep}{environment['PATH']}"

            result = subprocess.run(
                ["bash", str(installer)],
                cwd=root,
                env=environment,
                capture_output=True,
                text=True,
                check=False,
            )

            self.assertNotEqual(result.returncode, 0)
            self.assertFalse(marker.exists())
            self.assertIn("already exists", result.stdout)

    def test_windows_installer_targets_pas_dev_and_checks_prerequisites(self) -> None:
        content = WINDOWS_INSTALLER.read_text(encoding="utf-8")
        self.assertIn(EXPECTED_REPOSITORY, content)
        self.assertIn('set "BRANCH=dev"', content)
        self.assertIn('git clone --branch "%BRANCH%"', content)
        self.assertIn("where git", content)
        self.assertIn('findstr /r /c:"^8\\.0\\."', content)
        self.assertNotIn("mcmonkeyprojects/SwarmUI", content)


if __name__ == "__main__":
    unittest.main()
