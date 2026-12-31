# Repository scripts

Maintained operational scripts live here. Root-level launcher names and `launchtools/` script paths remain thin compatibility entry points; new code and documentation should use implementations under `scripts/`. Non-script runtime assets in `launchtools/` (Dockerfiles, extension list, bundled 7-Zip files) remain in place because existing application/container paths consume them.

## Script catalogue

| Script | Purpose | Usage |
|---|---|---|
| `launch-linux.sh` | Linux production launcher; builds when required and restarts on exit code 42. | `./launch-linux.sh [application arguments]` |
| `launch-linux-dev.sh` | Debug build and development launcher. | `./launch-linux-dev.sh [args]` |
| `launch-macos.sh` | macOS launcher with Python path preference and PyTorch MPS fallback. | `./launch-macos.sh [args]` |
| `launch-windows.bat` | Windows production build/launch bootstrap. | `launch-windows.bat [args]` |
| `launch-windows-dev.ps1` | Windows Debug build and launcher. | `./scripts/launch-windows-dev.ps1 [args]` |
| `install-linux.sh` | Clones PAS `dev`, provisions .NET 10 SDK if missing, then launches PAS. | `bash scripts/install-linux.sh [args]` |
| `install-windows.bat` | Checks Git/.NET 10, clones PAS `dev`, and launches it. | `scripts\install-windows.bat [args]` |
| `linux-dotnet-install.sh` | Idempotently provisions .NET 10 SDK. | `bash scripts/linux-dotnet-install.sh [install-directory]` |
| `linux-build-logic.sh`, `linux-path-fix.sh` | Shared Linux environment and build logic. | Sourced by launchers; not standalone. |
| `run_tests.sh`, `run_tests.bat` | Naming audit and NUnit tests. | `bash scripts/run_tests.sh` / `scripts\run_tests.bat` |
| `audit_repository_names.py` | Scans Git-index paths/blobs for retired identifiers. | `python3 scripts/audit_repository_names.py` |
| `comfy-install-linux.sh` | Explicit opt-in ComfyUI/PyTorch setup for AMD or NVIDIA. | `bash scripts/comfy-install-linux.sh amd` or `nv`; downloads a large inference stack. |
| `launch-open-docker.sh`, `launch-standard-docker.sh` | Builds and runs the Docker variants. | `bash scripts/launch-open-docker.sh` / `bash scripts/launch-standard-docker.sh` |
| `docker-open-inner.sh`, `docker-standard-inner.sh` | Docker container entry points. | Internal; do not run directly. |
| `windows-open-docker.bat`, `windows-standard-docker.bat` | Windows Docker helpers. | Run the corresponding batch file. |
| `pickle-to-safetensors.py`, `pickle_module.py` | Internal checkpoint conversion support. May install PyTorch/safetensors if invoked without them. | Internal application invocation. |
| `tests/` | Python regression tests. | `python3 -m unittest discover -s scripts/tests -v` |

## Installation footprint measurement

Run `python3 scripts/measure_install_footprint.py` from any directory inside a PAS Git checkout. It reports tracked working-tree bytes, Git metadata/object database bytes, their combined local checkout footprint, and existing runtime directories (`Data/`, `Models/`, `Output/`, `dlbackend/`, `src/bin/`) separately. The measurement is exact for the current local checkout, not a prediction of compressed network transfer bytes or future dependency downloads.

## Safety and operating rules

- Bootstrap installers clone the maintained `dev` branch; do not change this to `main`.
- The base PAS install provisions .NET only. ComfyUI/PyTorch installation is a separate explicit action.
- Do not run `comfy-install-linux.sh` unless the user intends to install the inference backend.
- Model weights are not installed by repository scripts.
- Runtime assets remain under `launchtools/` for compatibility; new script implementations belong under `scripts/`.
