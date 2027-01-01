# Personal AI Studio (PAS)

**Personal AI Studio (PAS)** is an independently maintained, local-first AI media studio built on the SwarmUI codebase.

The long-term goal is to bring image, video, and audio creation into a coherent production workflow: plan work, generate assets, organize scenes and shots, iterate on results, and assemble finished media. PAS is being developed incrementally; planned capabilities are not presented as implemented features.

> **Current foundation:** PAS currently inherits the SwarmUI v0.9.8 Beta codebase. The existing SwarmUI generation interface and backend integrations are the starting point while PAS establishes its own product identity, engineering policy, and roadmap.

![Current inherited interface](.github/images/studio-preview.jpg)

## Project principles

- **Free and local-first:** Prefer software and workflows that can run locally without mandatory paid APIs, subscriptions, hosted inference, or cloud GPU rentals.
- **User-controlled resources:** Do not download model weights or large AI runtimes as part of ordinary development or CI. Runtime dependencies and model downloads should be explicit and user-controlled.
- **Production-oriented:** Move beyond isolated generations toward repeatable, organized media-production workflows.
- **Modular engineering:** Keep responsibilities isolated, define module boundaries, use abstractions at real integration boundaries, and avoid tightly coupled or monolithic feature implementations.
- **Preserve working foundations:** Retain useful SwarmUI capabilities and change inherited core behavior only when there is a clear PAS requirement.
- **Transparent validation:** Report exactly which builds and tests ran. A successful static check is not proof of working GPU inference.

## Current status

PAS is in its foundation and initial production-workspace implementation phase.

| Area | Current position |
|---|---|
| Application foundation | PAS modular monolith (.NET 10 LTS / C# 14) |
| Web interface | Existing Razor Pages, JavaScript, and CSS |
| Generation integration | Existing backend and extension architecture, including ComfyUI |
| Desktop | Optional Avalonia native shell that embeds the web UI |
| Automated checks | Existing GitHub Actions build/check and NUnit workflows |
| PAS production workflows | Project domain, LiteDB persistence, versioned APIs, scene/shot workspace, managed asset ingestion and project asset library implemented; versioned .pasprod export/import preserves the complete project aggregate and registered media. Automatic ComfyUI job dispatch integration and .NET/HTTP runtime validation remain pending |
| Local installation | Deferred until the project owner is ready to download runtime dependencies |

The repository does not include model weights. Running the AI generation stack may require substantial downloads for Python packages, PyTorch, backend code, and models. Those downloads are separate from source-code development and GitHub Actions validation.

## Architecture at a glance

PAS currently uses a **modular monolithic architecture**, not microservices:

1. **Presentation:** Browser UI implemented with Razor Pages, JavaScript, CSS, and static assets.
2. **Application/server:** C# and ASP.NET Core coordinate application behavior, APIs, configuration, queues, and integrations.
3. **Extension and backend integration:** Built-in extensions connect the application to generation engines and related capabilities.
4. **Execution:** External or managed backends such as ComfyUI perform model execution using Python and their own dependencies.
5. **Desktop shell:** The optional Avalonia application embeds the web interface in a native window. It is a client shell, not a separate generation engine.

See [scripts/README.md](scripts/README.md) for the script catalogue and usage instructions. See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the current structure and module boundaries, and [docs/PRODUCTION_DOMAIN.md](docs/PRODUCTION_DOMAIN.md) for the initial project/scene/shot/asset/generation domain contracts. See [docs/PRODUCTION_ARCHIVE.md](docs/PRODUCTION_ARCHIVE.md) for the portable production export/import format, its contents and exclusions, and the future organization ownership model. See [docs/THEMING.md](docs/THEMING.md) for the theme registration and semantic token contract. See [Installation Footprint](docs/INSTALLATION_FOOTPRINT.md) for the distinction between the PAS server, optional ComfyUI execution stack, model storage, and potential dependency reductions.

## Development

### Branch policy

- **All PAS development work targets the single branch `dev`.**
- Do not create `dev/*`, feature, fix, or other agent work branches.
- Do not commit agent changes to `main`.
- The project owner controls any promotion from `dev` to `main`.

### Development requirements

- Read [AGENTS.md](AGENTS.md) before making changes.
- Follow the mandatory engineering and review rules in [docs/DEVELOPMENT_POLICY.md](docs/DEVELOPMENT_POLICY.md).
- Read [CONTRIBUTING.md](CONTRIBUTING.md) for the contribution workflow.
- Keep changes cohesive and scoped to one responsibility.
- Add tests and update documentation when behavior or contracts change.
- Use GitHub Actions for automated build and test validation where possible.

### Current toolchain

The PAS server, NUnit tests and optional Avalonia desktop shell target .NET 10 LTS (C# 14). The web application is built with ASP.NET Core. Install the .NET 10 SDK to build and run the project. The browser UI uses JavaScript, HTML/Razor, and CSS. The ComfyUI integration uses Python for repository-owned custom nodes.

Check the project files and workflows for authoritative versions before changing the toolchain. Do not upgrade frameworks or dependencies as incidental cleanup.

### Running checks

The repository already contains GitHub Actions workflows for:

- Building and formatting the .NET solution.
- Running application CI checks, including extension checks.
- Running NUnit unit tests through `scripts/run_tests.sh`.

These workflows validate code paths that can run in a hosted CI environment. They do not prove that a local GPU, model, or complete generation workflow works.

Local installation and inference testing are intentionally deferred during the current development phase. Do not install Python environments, PyTorch, ComfyUI, or model weights merely to contribute documentation or ordinary application code.

## Repository map

| Path | Responsibility |
|---|---|
| `src/` | Main C# application and web assets |
| `src/Pages/` | Razor Pages |
| `src/wwwroot/` | Browser JavaScript, CSS, images, and static files |
| `src/BuiltinExtensions/` | Extensions shipped with the application |
| `src/Extensions/` | Externally installed extensions |
| `Tests/` | NUnit tests |
| `Desktop/` | Optional Avalonia/WebView desktop shell |
| `scripts/` | Maintained launch, install, Docker, maintenance, and test scripts |
| `launchtools/` | Legacy script compatibility shims and non-script runtime assets |
| `.github/workflows/` | GitHub Actions automation |
| `docs/` | Product, architecture, and usage documentation |
| `Data/`, `Models/`, `Output/` | Runtime and user data; do not commit their contents |
| `dlbackend/` | Downloaded backend dependencies; do not modify upstream contents |

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for more detail.

## Upstream foundation and attribution

PAS is based on [SwarmUI](https://github.com/mcmonkeyprojects/SwarmUI), originally created and maintained by its upstream contributors. PAS retains inherited code and its applicable notices and licenses. See [LICENSE.txt](LICENSE.txt) and the notices in individual files and dependencies.

PAS-specific changes are maintained in this repository. Do not remove upstream attribution or assume that every optional backend, model, extension, or dependency has the same license as PAS. Review the applicable license before distributing bundled or generated components.

## Project links

- [PAS source repository](https://github.com/the-mindful-dude/pas)
- [Development policy](docs/DEVELOPMENT_POLICY.md)
- [Architecture guide](docs/ARCHITECTURE.md)
- [Contribution guide](CONTRIBUTING.md)
- [Agent instructions](AGENTS.md)
- [SwarmUI upstream](https://github.com/mcmonkeyprojects/SwarmUI)
- [SwarmUI documentation](https://github.com/mcmonkeyprojects/SwarmUI/tree/master/docs)

---

PAS is developed as a personal, community-visible project. Product scope, architecture changes, and releases remain under the project owner's direction.
