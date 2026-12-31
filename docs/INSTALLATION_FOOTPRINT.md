# Installation footprint and optional runtime components

This document separates the PAS application from the optional AI execution stack. It is an architecture and dependency review, not a measured disk-usage report: exact sizes depend on operating system, Python/PyTorch/CUDA versions, selected custom nodes, models and generated outputs.

## What is installed

| Component | Role | Required for browser UI? | Footprint considerations |
|---|---|---:|---|
| PAS server (.NET / ASP.NET Core) | Hosts the application, APIs and generation orchestration | Yes | Core runtime and build output |
| ComfyUI backend | Executes node-graph workflows and AI inference | No, if another backend is configured | Python environment, PyTorch and backend dependencies can be large |
| Model weights | Checkpoints, diffusion models, LoRAs, VAE, ControlNet and related files | No, but required for the selected generation workflow | Usually the largest disk consumer; individual files can be multiple GB |
| ComfyUI custom nodes | Adds workflow operations not included in core ComfyUI | No | Each node pack may add Python packages, native libraries and compatibility risk |
| Desktop shell | Optional Avalonia/WebView client for an already-running server | No | Not needed for the browser-based application |
| FFmpeg | Video/audio encoding and media utilities | No for basic image-only use | A system installation can be reused; the application checks it before looking for a ComfyUI-bundled copy |
| Local LLM support | Optional local language-model functionality through LLamaSharp | No for ordinary image generation | CPU/CUDA backend packages are currently referenced by the shared server dependency file |

## ComfyUI and disk usage

ComfyUI is a separate Python process used as an AI execution backend. PAS sends it workflow graphs and generation parameters; ComfyUI loads the selected model and executes the graph. The backend is useful for node-based image workflows and custom workflow compatibility, but it is not required merely to serve the PAS browser interface if another compatible backend is configured.

The main storage consumers are generally:

1. **Model files:** often several GB each. Multiple copies of the same model across PAS and ComfyUI directories waste space.
2. **PyTorch and accelerator packages:** GPU-enabled wheels and their native libraries can be large. They are required by the chosen inference environment, not by the C# web server.
3. **Python environments and ComfyUI:** the interpreter environment, backend source and installed packages add up independently of model files.
4. **Custom nodes:** avoid installing large collections speculatively. Every node can add packages and create version conflicts.
5. **Generated output and caches:** these grow over time and need a user-controlled retention/cleanup policy.

Use a shared model directory where the backend configuration supports it. Do not copy model files into multiple backend folders merely to make them discoverable. Keep custom nodes to the workflows actually used, and avoid installing a node manager or arbitrary node packs unless a concrete workflow requires them.

## Candidates for footprint reduction

These are candidates for a measured follow-up, not permission to remove functionality blindly.

### 1. Optional desktop packaging

The Avalonia desktop project is a WebView shell and does not start the generation engine. It should remain an optional distribution target and must not be a prerequisite for the browser application. The normal Linux launcher builds the server project directly, which already avoids building the desktop shell in that path.

### 2. LLamaSharp accelerator packages

src/SwarmUI.deps.props currently references both LLamaSharp.Backend.Cpu and LLamaSharp.Backend.Cuda12 unconditionally. If local LLM functionality is not part of the default PAS workflow, these packages are a strong candidate for an optional feature or extension boundary. Before changing this, trace all LLamaSharp call sites and verify how the packages are copied into build/publish output. Removing the CUDA package without that audit could break local LLM features.

### 3. Duplicate media tools

The application first checks for a system ffmpeg executable and then checks for a copy inside the ComfyUI environment. A single supported system installation can therefore avoid relying on a second bundled copy. Do not remove the fallback until platform-specific media workflows have been tested.

### 4. Model and cache retention

Model weights and generated output should stay outside source control and should not be downloaded by ordinary CI. Future cleanup tooling should report disk use and allow users to remove selected caches or unused models; it must never delete referenced project assets or models silently.

### 5. .NET toolchain

The server, tests and optional desktop shell now target .NET 10. The Linux and Windows bootstrap installers provision only the .NET 10 SDK, and CI builds/tests against .NET 10. This removes the obsolete .NET 8 SDK installation from the normal setup path. The Linux installer verifies the requested SDK, skips it when already present, downloads the installer script only when necessary, and cleans up its temporary files. The .NET 10 SDK includes the matching .NET and ASP.NET Core runtimes, so separate runtime installation is unnecessary.

## Safe installation principles

- Install the browser server independently of optional desktop tooling.
- Make the ComfyUI self-start backend an explicit choice where possible; support connecting to an already-running external ComfyUI instance.
- Do not download model weights until the user chooses a model/workflow.
- Keep model locations configurable and support shared model directories.
- Install only the custom nodes required by selected workflows.
- Do not bundle GPU-specific packages in the base server unless a core feature requires them.
- Make cache/output cleanup visible, scoped and reversible where practical.
- Report actual installed sizes by component before attempting automated removal.

## Measured repository baseline (2026-12-31)\n\nThe GitHub repository API reported 43,948 KB (45.00 MB / approximately 42.92 MiB) for repository storage. Summing the current tracked Git tree reported 46,363,000 bytes (46.36 MB / approximately 44.22 MiB) across 523 files. These are repository/source figures, not a fresh-clone transfer measurement or installed application size. A local clone measurement from `scripts/measure_install_footprint.py` reports its actual Git object database and working tree.\n\nThe Linux bootstrap clones full `dev` history and tags, then provisions the .NET 10 SDK if missing. For a Linux x64 planning estimate, the .NET 10.0.404 SDK archive was reported at 243,138,887 bytes (about 232 MiB) and about 626 MB after extraction by a third-party installation measurement; the exact current 10.0.405 archive and installed size were not independently measured here. Allow roughly 240–250 MB of additional SDK download and around 600–650 MB of SDK disk space as a planning estimate, not a guarantee. The first launcher build also restores NuGet dependencies and creates build output, whose size depends on package/runtime closure and cache state. If .NET 10 is already installed either in the user-local SDK location or on the system `PATH`, the Linux installer now reuses it and skips a duplicate SDK download. [Microsoft .NET 10 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). API-mode ComfyUI requires no local Python/PyTorch/model download. Self-Start ComfyUI, PyTorch, custom nodes and model weights are separate optional downloads and can add multiple GB.\n\n## Current limitations of this review

No full installation was performed and no model/PyTorch packages were downloaded. Exact package sizes and runtime dependency closure have not been measured. The LLamaSharp dependency graph and every ComfyUI installer path still need source-level tracing before any dependency is removed or made optional.