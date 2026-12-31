from pathlib import Path
import unittest

ROOT=Path(__file__).resolve().parents[2]

class ScriptLayoutTests(unittest.TestCase):
    def test_operational_implementations_are_centralized(self):
        required=(
            "launch-linux.sh","launch-linux-dev.sh","launch-macos.sh",
            "launch-windows.bat","launch-windows-dev.ps1",
            "install-linux.sh","install-windows.bat",
            "linux-build-logic.sh","linux-path-fix.sh","linux-dotnet-install.sh",
            "audit_repository_names.py","run_tests.sh","run_tests.bat",
            "measure_install_footprint.py","launch-open-docker.sh","launch-standard-docker.sh",
        )
        for name in required:
            with self.subTest(script=name):
                self.assertTrue((ROOT/"scripts"/name).is_file())

    def test_root_launchers_remain_compatibility_wrappers(self):
        for name in ("launch-linux.sh","launch-linux-dev.sh","launch-macos.sh","launch-windows.bat","launch-windows-dev.ps1"):
            with self.subTest(entrypoint=name):
                content=(ROOT/name).read_text(encoding="utf-8")
                self.assertIn("scripts",content)

    def test_legacy_launchtools_paths_remain_compatibility_wrappers(self):
        for name in ("install-linux.sh","install-windows.bat","linux-build-logic.sh","linux-path-fix.sh","linux-dotnet-install.sh","audit_repository_names.py","run_tests.sh"):
            with self.subTest(entrypoint=name):
                content=(ROOT/"launchtools"/name).read_text(encoding="utf-8")
                self.assertIn("scripts",content)
                if name.endswith(".sh"):
                    self.assertNotIn("SCRIPT_DIR=",content)

    def test_scripts_readme_documents_measurement_and_tests(self):
        content=(ROOT/"scripts"/"README.md").read_text(encoding="utf-8")
        self.assertIn("measure_install_footprint.py",content)
        self.assertIn("unittest discover -s scripts/tests",content)

if __name__=="__main__": unittest.main()
