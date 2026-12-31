# Repository Baseline — Phase 01

**Branch inspected:** `dev`  
**Commit inspected:** `299b583084ea068a500d343fc657edaa4ba071e4`  
**Purpose:** Record the verified implementation surface before repository renaming or production-domain changes.

This is an inventory of the current code, not a claim that the proposed production features already exist. The tracked-tree inventory was read from the Git tree API; source files and workflow definitions were inspected directly. A complete content-wide search for every inherited-name occurrence remains pending because GitHub's code-search endpoint returned an incomplete index. Do not treat the path inventory below as a complete text-match report.

## 1. Tracked repository inventory

The recursive Git tree at the current Phase 02 review contains **566 tracked entries (492 blobs)** and was not truncated.

| Area | Entries | Responsibility |
|---|---:|---|
| `src/` | 339 | Main .NET application, browser assets, APIs, backends and built-in extensions |
| `docs/` | 113 | Product, developer and feature documentation |
| `.agents/` | 20 | Agent skills and project-specific agent material |
| `launchtools/` | 30 | Cross-platform build, install, launch and test helpers |
| `.github/` | 11 | GitHub workflows, templates and repository images |
| `Desktop/` | 8 | Optional Avalonia/WebView desktop client |
| `Tests/` | 5 | NUnit test project and test/support files |
| `languages/` | 15 | Localization resources |
| `colab/` | 2 | Colab launch/support files |
| Other root files/directories | 23 | Solution, license, root documentation, launch scripts and repository configuration |

### Main source areas

The `src/` tree has these top-level modules:

- `Accounts/`: users, roles, sessions, authentication and user image-history behavior.
- `Backends/`: backend abstractions, registration, scheduling, resource claims and backend lifecycle.
- `BuiltinExtensions/`: shipped integrations, including ComfyUI and other backend/UI extensions.
- `Core/`: process startup, settings, web host, extension lifecycle and application-wide coordination.
- `DataHolders/`: shared data structures.
- `Extensions/`: externally installed extension location.
- `LLMs/`: language-model related logic.
- `Media/`: media file abstractions and image/audio/video types.
- `Pages/`: Razor Pages and shared layouts.
- `Text2Image/`: generation parameters, models, prompt handling and generation engine.
- `Utils/`: cross-cutting utilities, output metadata, page models and helper services.
- `WebAPI/`: API registration and endpoint implementations.
- `wwwroot/`: CSS, themes, JavaScript, fonts and static media assets.
- `srcdata/`: application-owned static/runtime support data.

The repository root also contains `Studio.sln`, the main application project under `src/`, the NUnit test project, the desktop project, platform launch scripts, and two GitHub Actions workflows.

## 2. Current projects and toolchain

| Project | Current configuration | Notes |
|---|---|---|
| Main server | `src/Studio.Server.csproj`, `net8.0` | ASP.NET Core web SDK; assembly/title/product are currently inherited SwarmUI identifiers |
| Tests | `Tests/Tests.csproj`, `net8.0` | NUnit 4.6.1, Microsoft.NET.Test.Sdk 18.9.0 and NUnit3TestAdapter 6.3.0 |
| Desktop | `Desktop/Desktop.csproj`, `net8.0` | Avalonia 12.1.1 and Avalonia.Controls.WebView 12.1.0 |
| Solution | `Studio.sln` | Includes the main server, tests and desktop projects |

The main application imports `src/SwarmUI.deps.props`. Its current package references include FreneticUtilities, Hardware.Info, LiteDB, LLamaSharp CPU/CUDA backends, Newtonsoft.Json, Magick.NET and ATL.

The main application currently targets .NET 8. Its startup calls `CheckDotNet("10")`, but inspection of that helper shows this is a non-fatal warning that .NET 10 will be required by a future version; it does not prevent the current .NET 8 application from starting. The Linux launcher may install .NET 10 only when `DOTNET_ROOT` points to its own/user-local installation and the SDK is absent. CI currently provisions the .NET 8 SDK.

## 3. Generation UI and theme composition

The existing generation interface is a Razor Pages application and must remain the primary generation experience.

- `src/Pages/Text2Image.cshtml` is the main generation page. It composes the Generate, Simple, Utilities, User and Server tabs and renders extension-provided tab headers/bodies.
- `src/Pages/_Generate/GenerateTab.cshtml` contains the existing generation controls and the input / image / history layout. It wires generation actions to existing JavaScript handlers such as `mainGenHandler.doGenerate()`.
- `src/Pages/Shared/_Layout.cshtml` is the shared document shell. It loads Bootstrap, Select2, `site.css`, common JavaScript and the selected theme stylesheets.
- `src/wwwroot/css/site.css` owns global application styles and shared CSS variables.
- `src/wwwroot/css/genpage.css` owns generation-page layout and presentation.
- `src/wwwroot/css/themes/` contains the existing themes. `modern.css` provides shared modern-theme rules; specific files provide theme variants.
- `src/wwwroot/js/genpage/` contains generation-page JavaScript, with separate areas for generation tabs, controls, helpers and server interaction.

Theme registration is currently in `WebServer.PreInit()`. Themes are represented by `WebServer.ThemeData` and registered with CSS paths and a dark/light flag. The shared layout loads the selected theme. The current theme selection can be overridden by page data or the `sui_theme_id` cookie.

The extension boundary is material: `WebServer` exposes extension-provided page header/footer content, generation tab header/body content, shared JavaScript/CSS assets and registered themes. New production UI must coexist with these hooks and must not remove or bypass existing generation controls.

## 4. Generation request and output path

The inspected request path is:

1. `WebAPI/T2IAPI.Register()` registers synchronous and WebSocket generation endpoints, history operations and media editing endpoints.
2. `GenerateText2ImageWS()` receives the WebSocket request and dispatches `GenT2I_Internal()`; the direct HTTP generation route uses the same internal handler.
3. `GenT2I_Internal()` parses request parameters, creates generation claims and schedules per-image work through `T2IEngine.CreateImageTask()`.
4. `T2IEngine` fires pre-generation hooks, asks `Program.Backends.GetNextT2IBackend()` for a compatible available backend, and calls the backend's `GenerateLive()` method.
5. The engine handles generated media, previews, backend release, post-generation hooks and batch events.
6. The API's save callback calls `Session.SaveImage()` unless the request explicitly disables saving or excludes an intermediate output.
7. History listing reads files from the user's output directory and resolves metadata/preview information through `OutputMetadataTracker`.

Backend scheduling and lifecycle live in `Backends/BackendHandler.cs`; backend-specific protocols live behind `AbstractBackend` derivatives and built-in extension adapters. The ComfyUI integration is in `BuiltinExtensions/ComfyUIBackend/`. Keep its protocol, node IDs and workflow details inside that integration.

Generation history is currently file-oriented, not a first-class project/shot record. Existing metadata can associate with output files, but the inspected API does not establish a Project → Scene → Shot ownership model. The future production layer should link to existing generated media without replacing or mutating the generation engine's current behavior.

## 5. Existing persistence

There is no verified application-wide migration framework in the inspected implementation.

Current persistence is split by responsibility:

- **Users, sessions and presets:** LiteDB file `Data/Users.ldb`, opened by `Accounts/SessionHandler`. Collections include users, sessions, T2I presets, generic data, login sessions and OAuth lookup records.
- **Roles and tracked permissions:** `Data/Roles.fds`, using the Frenetic Data Syntax configuration format.
- **User settings:** serialized settings stored in user records and loaded through the existing configuration/settings machinery.
- **Generated media:** media files saved to each user's configured output directory; history listing scans those directories.
- **Output metadata and previews:** LiteDB `swarm_metadata.ldb`, stored per output folder when configured or centrally under the application data directory otherwise. Collections hold metadata and preview data keyed by filename.

These stores are independent of one another and have different lifecycle/backup behavior. In particular, output media are filesystem objects and should not be assumed to be transactionally coupled to LiteDB metadata. New project persistence must define migration, referential integrity, file ownership, backup/restore and orphan cleanup explicitly. Do not repurpose the existing user database as a catch-all production database.

## 6. Existing tests and CI coverage

### NUnit tests

The test project currently contains four C# files: a shared `TestBase` base and test files for media, prompt handling and utilities. The visible fixtures cover deterministic logic such as media metadata/data-string handling, prompt splitting/joining, legacy prompt conversion, prompt-region tag removal and filename cleaning. This is not a comprehensive integration suite for real backend generation or media export.

The test script is `launchtools/run_tests.sh`; it changes to the repository root, sources the Linux path helper and runs:

```bash
dotnet test Tests/Tests.csproj --configuration Release
```

### GitHub Actions

Two workflows exist:

- `.github/workflows/build-and-check.yml`
  - Builds `Studio.sln` in Release.
  - Runs `dotnet format --verify-no-changes`.
  - Runs `dotnet format style --verify-no-changes`.
  - Starts the application in CI-test mode.
  - Starts the application in CI-test-extension mode.
- `.github/workflows/unit-tests.yml`
  - Runs `bash ./launchtools/run_tests.sh`.

Both workflows currently use Ubuntu and `actions/setup-dotnet` with .NET 8.x. The YAML contains no explicit model-weight download step. CI boot-mode behavior should still be verified through actual workflow runs before claiming that every runtime path is independent of model downloads. The Actions runs endpoint returned no runs for the inspected current `dev` head; therefore no green CI result is claimed here.

### Lightweight validation

The repository naming guard has an isolated Python regression suite covering clean trees, stale tracked paths, stale content, historical-manifest exemption, binary assets, UTF-8 BOM text, and BOM-marked UTF-16/UTF-32 text in both endiannesses. Run it before the full repository audit:

```bash
python3 -m unittest discover -s launchtools/tests -v
python3 launchtools/audit_repository_names.py
```

These commands are suitable for source-level validation without running inference:

```bash
dotnet build Studio.sln --configuration Release --no-restore
dotnet test Tests/Tests.csproj --configuration Release --no-build --no-restore
dotnet format Studio.sln --verify-no-changes --no-restore
dotnet format style Studio.sln --verify-no-changes --no-restore
```

The `--no-restore` variants require the relevant NuGet packages to already be cached. On a clean machine, restore/build may download ordinary .NET packages; none of these commands should download model weights or start GPU inference. The CI-equivalent commands remain authoritative for the current workflow configuration.

## 7. First-pass production vocabulary and module ownership

The following terms are the agreed domain vocabulary for the new production layer. They are design concepts, not currently implemented domain entities.

| Concept | Responsibility | Ownership boundary |
|---|---|---|
| **Project** | Independent production workspace, identity, settings and lifecycle | Production application/domain |
| **Scene** | Narrative or structural grouping inside one project | Project production domain |
| **Shot** | Individual planned visual/audio unit, creative direction, duration and status | Project production domain |
| **Asset** | Imported or generated media reference, metadata, versions and provenance | Asset/media library; stores references to files, not backend protocol state |
| **Generation job/history** | Request state, progress, cancellation, errors, timestamps and produced asset links | Production orchestration; delegates actual inference to the existing generation engine |

The production layer owns project organization and associations. The existing generation UI, `T2IAPI`, `T2IEngine`, backend scheduler and backend adapters continue to own generation capabilities and protocols. The production layer should request generation through an explicit application boundary and associate resulting media with a shot after completion.

Keep this as a modular monolith. Avoid introducing a separate process, service or database server without a documented requirement.

## 8. Inherited-name path inventory and disposition

The initial case-insensitive tracked-path scan found 11 inherited-name paths. The subsequent complete text/configuration audit and the disposition of these paths are recorded in [the migration manifest](IDENTIFIER_MIGRATION.md).

| Tracked path | Initial disposition |
|---|---|
| `Studio.sln` | Repository-owned solution identifier; renamed from the inherited solution filename in Phase 02 |
| `Tests/` | Repository-owned test directory; migrated from the inherited test directory in Phase 02 |
| `Tests/Tests.csproj` | Repository-owned test project and assembly; migrated in Phase 02 |
| `Tests/TestBase.cs` | Repository-owned test base and namespace; migrated to `Studio.Tests` / `TestBase` in Phase 02 |
| `Tests/MediaFileTests.cs` | Repository-owned test file; namespace migrated to `Studio.Tests` in Phase 02 |
| `Tests/PromptHandlerTests.cs` | Repository-owned test file; namespace migrated to `Studio.Tests` in Phase 02 |
| `Tests/UtilitiesTests.cs` | Repository-owned test file; namespace migrated to `Studio.Tests` in Phase 02 |
| `src/Studio.Server.csproj` | Repository-owned server project filename; renamed in Phase 02 while preserving output assembly `SwarmUI` |
| `src/SwarmUI.deps.props` | Preserved because it is imported by both the server project and the externally consumed extension property sheet |
| `src/SwarmUI.extension.props` | Preserved as an external extension build contract; third-party extension projects import this exact path |
| `src/BuiltinExtensions/GridGenerator/Assets/swarmui_gridgen_local.js` | Built-in extension asset filename; inspect all references and extension expectations before deciding whether to rename |
| `.github/images/studio-preview.jpg` | Renamed in Phase 02; README and inherited GPU guide references updated |

Additional inherited identity is present in C# namespaces (for example `SwarmUI.Core`, `SwarmUI.Media`, `SwarmUI.Text2Image`), assembly/product metadata, UI text and extension-facing concepts. The complete text/configuration audit and the ownership classification are recorded in [Inherited Identifier Audit and Migration Manifest](IDENTIFIER_MIGRATION.md).

Preserve upstream authorship, copyright/license notices, upstream provenance, external API routes, metadata keys, ComfyUI node/protocol names and compatibility identifiers unless a separate compatibility plan explicitly authorizes a change. Do not rename or edit downloaded dependencies or runtime/user data.

## 9. Explicit non-goals for this phase

- Do not replace or remove the inherited generation interface.
- Do not change backend protocols, ComfyUI nodes, generation parameters or output formats.
- Do not implement project/scene/shot persistence before defining its data model and migration strategy.
- Do not rename files until the content/reference scan and ownership classification are complete.
- Do not download model weights, install PyTorch/ComfyUI, run inference or provision GPU infrastructure.
- Do not claim CI success without a completed GitHub Actions run.

## 10. Phase 02 implementation status and next handoff

The initial repository-owned solution, server-project filename, test directory/project/namespace/base-class and desktop assembly/display identifiers have been migrated. Launch, install, build, test, workflow and documentation references were updated. The server assembly/executable name `SwarmUI` and external extension/ComfyUI compatibility contracts remain unchanged. A deterministic stale-reference audit is wired into the build workflow and Linux test launcher; its positive and negative behavior was validated in a temporary Git repository. The GitHub Actions API has not returned a run for the pushed commits, so solution build, formatting and NUnit results remain unverified.

The remaining Phase 02 work is to execute the audit against a complete checkout, review any residual hits, and obtain CI build/test results. Phase 03 can then focus on the shared visual theme and layout system without carrying unresolved repository path changes.
