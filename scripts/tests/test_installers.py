from __future__ import annotations

import os
import subprocess
import tempfile
import unittest
from pathlib import Path


REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
LINUX_INSTALLER = REPOSITORY_ROOT / "scripts" / "install-linux.sh"
WINDOWS_INSTALLER = REPOSITORY_ROOT / "scripts" / "install-windows.bat"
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
(destination / "scripts").mkdir(parents=True)
dotnet = destination / "scripts" / "linux-dotnet-install.sh"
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
            self.assertEqual(clone_args[4], str(root / "PAS"))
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
            (root / "PAS").mkdir()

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


    def test_linux_dotnet_installer_avoids_duplicate_runtime_downloads_and_is_idempotent(self) -> None:
        installer_source = (REPOSITORY_ROOT / "scripts" / "linux-dotnet-install.sh").read_text(encoding="utf-8")
        self.assertNotIn("--runtime", installer_source)
        self.assertNotIn("install_sdk_if_missing \"8.0\"", installer_source)
        self.assertIn("install_sdk_if_missing \"10.0\"", installer_source)
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            tools = root / "bin"
            tools.mkdir()
            temp_dir = root / "tmp"
            temp_dir.mkdir()
            install_dir = root / "dotnet"
            sdk_log = root / "installed-sdks.log"
            install_log = root / "install-calls.log"

            wget_stub = tools / "wget"
            wget_stub.write_text(
                """#!/usr/bin/env bash
set -euo pipefail
printf "download\\n" >> "$PAS_DOTNET_WGET_LOG"
while [[ $# -gt 0 ]]; do
    if [[ "$1" == "-O" ]]; then
        output="$2"
        shift 2
    else
        shift
    fi
done
cat > "$output" <<'DOTNET_INSTALL'
#!/usr/bin/env bash
set -euo pipefail
channel=""
install_dir=""
while [[ $# -gt 0 ]]; do
    case "$1" in
        --channel) channel="$2"; shift 2 ;;
        --install-dir) install_dir="$2"; shift 2 ;;
        *) shift ;;
    esac
done
printf '%s\\n' "$channel" >> "$PAS_DOTNET_INSTALL_LOG"
printf '%s\\n' "$channel.0.100" >> "$PAS_DOTNET_SDKS"
mkdir -p "$install_dir"
cat > "$install_dir/dotnet" <<'DOTNET'
#!/usr/bin/env bash
cat "$PAS_DOTNET_SDKS"
DOTNET
chmod +x "$install_dir/dotnet"
DOTNET_INSTALL
chmod +x "$output"
""",
                encoding="utf-8",
            )
            wget_stub.chmod(0o755)
            dotnet_stub = tools / "dotnet"
            dotnet_stub.write_text("#!/usr/bin/env bash\\nexit 0\\n", encoding="utf-8")
            dotnet_stub.chmod(0o755)
            installer = root / "linux-dotnet-install.sh"
            installer.write_text(installer_source, encoding="utf-8")
            installer.chmod(0o755)

            environment = os.environ.copy()
            environment["PATH"] = f"{tools}{os.pathsep}{environment['PATH']}"
            environment["TMPDIR"] = str(temp_dir)
            environment["PAS_DOTNET_SDKS"] = str(sdk_log)
            environment["PAS_DOTNET_INSTALL_LOG"] = str(install_log)
            wget_log = root / "wget.log"
            environment["PAS_DOTNET_WGET_LOG"] = str(wget_log)

            first = subprocess.run(
                ["bash", str(installer), str(install_dir)],
                env=environment,
                capture_output=True,
                text=True,
                check=False,
            )
            self.assertEqual(first.returncode, 0, first.stdout + first.stderr)
            self.assertEqual(sdk_log.read_text(encoding="utf-8").splitlines(), ["10.0.0.100"])
            self.assertEqual(install_log.read_text(encoding="utf-8").splitlines(), ["10.0"])
            self.assertEqual(wget_log.read_text(encoding="utf-8").splitlines(), ["download"])
            self.assertEqual(list(temp_dir.iterdir()), [])

            second = subprocess.run(
                ["bash", str(installer), str(install_dir)],
                env=environment,
                capture_output=True,
                text=True,
                check=False,
            )
            self.assertEqual(second.returncode, 0, second.stdout + second.stderr)
            self.assertEqual(install_log.read_text(encoding="utf-8").splitlines(), ["10.0"])
            self.assertEqual(wget_log.read_text(encoding="utf-8").splitlines(), ["download"])
            self.assertIn("already installed", second.stdout)
            self.assertEqual(list(temp_dir.iterdir()), [])


    def test_system_dotnet10_sdk_skips_user_local_download(self) -> None:
        installer_source = (REPOSITORY_ROOT / "scripts" / "linux-dotnet-install.sh").read_text(encoding="utf-8")
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            tools = root / "bin"
            tools.mkdir()
            install_dir = root / "dotnet"
            download_marker = root / "wget-called"

            dotnet_stub = tools / "dotnet"
            dotnet_stub.write_text(
                "#!/usr/bin/env bash\\necho '10.0.405 [/usr/share/dotnet/sdk]'\\n",
                encoding="utf-8",
            )
            dotnet_stub.chmod(0o755)
            wget_stub = tools / "wget"
            wget_stub.write_text(
                f"#!/usr/bin/env bash\\ntouch '{download_marker}'\\nexit 88\\n",
                encoding="utf-8",
            )
            wget_stub.chmod(0o755)

            installer = root / "linux-dotnet-install.sh"
            installer.write_text(installer_source, encoding="utf-8")
            installer.chmod(0o755)
            environment = os.environ.copy()
            environment["PATH"] = f"{tools}{os.pathsep}{environment['PATH']}"

            result = subprocess.run(
                ["bash", str(installer), str(install_dir)],
                env=environment,
                capture_output=True,
                text=True,
                check=False,
            )

            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn("already available on PATH", result.stdout)
            self.assertFalse(download_marker.exists())
            self.assertFalse((install_dir / "dotnet").exists())

    def test_all_dotnet_projects_and_ci_target_net10(self) -> None:
        project_files = [
            REPOSITORY_ROOT / "src" / "Studio.Server.csproj",
            REPOSITORY_ROOT / "Tests" / "Tests.csproj",
            REPOSITORY_ROOT / "Desktop" / "Desktop.csproj",
        ]
        for project_file in project_files:
            with self.subTest(project=project_file.relative_to(REPOSITORY_ROOT)):
                content = project_file.read_text(encoding="utf-8-sig")
                self.assertIn("<TargetFramework>net10.0</TargetFramework>", content)
                self.assertNotIn("net8.0", content)

        workflow_files = [
            REPOSITORY_ROOT / ".github" / "workflows" / "build-and-check.yml",
            REPOSITORY_ROOT / ".github" / "workflows" / "unit-tests.yml",
        ]
        for workflow_file in workflow_files:
            with self.subTest(workflow=workflow_file.relative_to(REPOSITORY_ROOT)):
                content = workflow_file.read_text(encoding="utf-8")
                self.assertIn("10.x", content)
                self.assertNotIn("8.x", content)

        linux_installer = (REPOSITORY_ROOT / "scripts" / "linux-dotnet-install.sh").read_text(encoding="utf-8")
        self.assertIn('install_sdk_if_missing "10.0"', linux_installer)
        self.assertNotIn('install_sdk_if_missing "8.0"', linux_installer)

    def test_windows_installer_targets_pas_dev_and_checks_prerequisites(self) -> None:
        content = WINDOWS_INSTALLER.read_text(encoding="utf-8")
        self.assertIn(EXPECTED_REPOSITORY, content)
        self.assertIn('set "BRANCH=dev"', content)
        self.assertIn('git clone --branch "%BRANCH%"', content)
        self.assertIn("where git", content)
        self.assertIn('findstr /r /c:"^10\\.0\\."', content)
        self.assertNotIn("mcmonkeyprojects/SwarmUI", content)


if __name__ == "__main__":
    unittest.main()
