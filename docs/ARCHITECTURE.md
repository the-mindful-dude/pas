# PAS Architecture

This document describes the architecture currently present in the repository and the constraints for evolving it. It distinguishes verified existing structure from proposed PAS architecture; a planned component must not be described as implemented.

## 1. Architectural summary

The application currently inherits the SwarmUI **modular monolithic** architecture. The agreed product direction is to retain its generation interface and capabilities while introducing a separate production workspace. The generation interface may be restyled (theme, layout, spacing, typography, borders and corner radii); replacing it is not the plan.

The main application targets .NET 10 LTS and uses C# 14. It serves a browser-based interface and coordinates generation backends through its application and extension infrastructure. A backend such as ComfyUI performs model execution in its own Python environment and process.

The repository also contains an optional Avalonia desktop project. It embeds the web application in a native WebView; it is a desktop client shell, not a second implementation of the generation engine.

This is not currently a microservices architecture. Keep the deployment and development model simple unless a concrete requirement justifies a separate process or service.

## 2. Current conceptual architecture

```text
User
 |
 +--> Browser
 |      |
 |      v
 |   Razor Pages / HTML / CSS / JavaScript
 |      |
 |      v
 +--> ASP.NET Core / C# application
        |
        +--> HTTP API and application services
        |
        +--> Generation orchestration and shared domain/application logic
        |
        +--> Extension and backend integration boundaries
                 |
                 +--> ComfyUI integration
                 |      |
                 |      v
                 |   ComfyUI process (Python / PyTorch / custom nodes)
                 |
                 +--> Other supported backend integrations

Optional desktop client:
Avalonia native window --> WebView --> existing web application URL
```

The diagram is a responsibility map, not a claim that every internal component is already isolated behind a formal interface. Inspect the implementation before depending on a specific class or API.

## 3. Main technologies and projects

| Area | Current technology or project |
|---|---|
| Main server | .NET 10, C# 14, ASP.NET Core |
| Web presentation | Razor Pages, HTML, CSS, JavaScript |
| Generation integration | Built-in extensions and backend abstractions |
| ComfyUI execution | Separate Python-based backend and its dependencies |
| Tests | NUnit in `Tests/` |
| Desktop shell | Avalonia UI and `Avalonia.Controls.WebView` |
| Automation | GitHub Actions |

The solution file, `Studio.sln`, includes:

- `src/Studio.Server.csproj`: the main server/application.
- `Tests/Tests.csproj`: isolated C# unit tests.
- `Desktop/Desktop.csproj`: optional native desktop shell.

The server, test project and optional desktop shell target .NET 10. The Linux and Windows bootstrap installers and CI provision the .NET 10 SDK. Confirm package compatibility and the supported .NET runtime before changing the toolchain.

## 4. Repository areas and ownership

### Main application: `src/`

The main application contains the server, application behavior, web presentation, backend integrations, and built-in extensions.

Important areas documented by the repository:

- `src/Pages/`: Razor Pages and server-rendered page markup.
- `src/wwwroot/js/`: browser JavaScript.
- `src/wwwroot/css/`: browser stylesheets and themes.
- `src/BuiltinExtensions/`: extensions shipped with the application.
- `src/Extensions/`: externally installed extensions.
- `src/BuiltinExtensions/ComfyUIBackend/ExtraNodes/`: repository-maintained Python nodes supplied to managed ComfyUI instances.
- `src/WebAPI/` and other API-related source: inspect the current tree to identify exact API ownership before editing.

The source has legacy areas and evolving conventions. Do not infer that every directory is a clean domain module or that every internal class is a stable public contract.

### Tests: `Tests/`

The NUnit project is intended for isolated C# logic. The existing CI invokes it through `scripts/run_tests.sh`.

GPU-backed generation, real model loading, and complete media inference are not proven by these unit tests. Keep ordinary unit tests independent of model weights and GPU hardware.

### Desktop: `Desktop/`

The Desktop project uses Avalonia and an embedded native WebView.

The inspected entry point defaults to `http://localhost:7801`, accepts an optional URL argument, and can accept a browser data directory. Its main window loads that URL, handles browser storage configuration, synchronizes the document title with the native window, and retries navigation after a failed load.

The inspected desktop entry point does **not** start the SwarmUI server or ComfyUI. The web application must already be reachable at the configured URL. Treat Desktop as an optional presentation client until a separately designed lifecycle integration exists.

Linux support needs runtime verification because the inherited README notes that Desktop mode has not been tested there and may require a compatible WebView implementation. Do not make Desktop a prerequisite for the browser application.

### Downloaded dependencies and runtime data

- `dlbackend/` and downloaded upstream node/backend directories are dependency checkouts or reference material. Do not edit them as if they were PAS-owned source.
- `Data/`, `Models/`, and `Output/` contain runtime or user data. Never modify or commit their contents.
- `src/bin/` and `src/obj/` are generated output.

## 5. Runtime boundaries

The primary boundary to preserve is between the application and generation engines.

The application should own user-facing workflows, project state, request validation, orchestration, and the contracts that describe generation work. A backend adapter should translate those contracts into the protocol and data format required by a specific engine.

ComfyUI-specific concepts such as node graphs, node identifiers, Python package details, and ComfyUI process management should remain inside the ComfyUI integration unless the user is explicitly working with a ComfyUI-native workflow.

The same principle applies to future engines and media tools: isolate their protocols and process management behind adapters instead of allowing their implementation details to spread through the application.



### ComfyUI process ownership

The built-in ComfyUI extension already exposes two distinct backend types: `comfyui_selfstart` (`ComfyUISelfStartBackend`) and `comfyui_api` (`ComfyUIAPIBackend`). Both share `ComfyUIAPIAbstractBackend`, so generation, node metadata, HTTP requests and WebSocket job streaming use the same adapter contract. The self-start implementation owns process launch/shutdown and Python dependency validation; the URL implementation only connects to an independently managed HTTP(S) endpoint. Keep those lifecycle responsibilities separate: API mode must never trigger managed Python/package installation or terminate the external ComfyUI process.

The API endpoint is a server-to-server connection. Its base URL may include a reverse-proxy path prefix, but must be an absolute HTTP(S) URL without embedded credentials, query parameters or fragments. The API adapter appends its own `/api` path. External instances must independently provide compatible custom nodes and model paths; the API connection does not synchronize those dependencies.

## 6. Intended PAS evolution

The product direction is a local-first AI media production studio. The existing generation interface remains part of the application and will be visually restyled rather than replaced. A distinct production workspace will manage multiple independent projects. Each project will own its scenes, shots, assets and generation history. The following are architectural goals, not claims about existing functionality.

### 6.1 Production domain

The initial production domain baseline is implemented in `src/Production/Domain` and the application ports/use cases in `src/Production/Application`. `ProductionProject` owns its ordered scenes, project-scoped asset catalog and generation history; each scene owns ordered shots. Typed GUID IDs, lifecycle validation, asset reuse links, backend-neutral generation snapshots and repository/dispatcher ports are in place. LiteDB persistence, versioned project lifecycle API endpoints and the `/Production` browser workspace are implemented. The workspace now supports ordered scene and shot creation, editing, reordering and non-destructive archival through project-scoped versioned endpoints. Managed project media ingestion and project-scoped content streaming are implemented behind `IProductionMediaStorage`; backend output bytes can be ingested through `ProductionGenerationOutputService` with deterministic retry identities. The workspace also provides a versioned .pasprod export/import path that packages the complete project aggregate and registered media, validates archive integrity, and preserves stable production IDs while regenerating destination-local storage keys. The concrete adapter from the existing ComfyUI generation lifecycle remains pending, as do timelines and richer media assembly tools.

Do not implement these responsibilities in one project manager or one database record. Keep the aggregate root responsible for ownership and invariant enforcement. See [PRODUCTION_DOMAIN.md](PRODUCTION_DOMAIN.md) for the implemented model and its explicit boundaries.

### 6.2 Application orchestration

Long-running generation and media processing are represented as explicit jobs with observable state. `ProductionGenerationService` owns backend-neutral lifecycle transitions; `ProductionGenerationOutputService` coordinates backend output ingestion; `IProductionMediaStorage` isolates byte storage. Backend adapters perform request translation and engine-specific operations without moving protocol details into the domain.

Stable project/job/output identities make output writes retry-safe. New files are removed when aggregate registration fails, while pre-existing files are retained for recovery after a retry. The remaining dispatcher integration must preserve these boundaries across process restarts, cancellation, duplicate callbacks and partial output.

### 6.3 Media pipeline

Keep media assembly and transformation separate from model inference. The initial media storage adapter streams supported image/audio/video containers to a managed local directory, detects formats from signatures, hashes content and returns opaque keys. It does not transcode or decode media. Future thumbnailing, scanning and assembly tools should be invoked through controlled adapters with validated arguments and managed process lifetimes.

### 6.4 Persistence

Choose persistence based on actual consistency and query requirements. Keep domain/application logic independent of a particular storage implementation. Do not introduce a database migration or storage framework before the project has an agreed data model and migration strategy.

### 6.5 User interface

The UI should present production concepts and application state, not own domain rules. Keep components focused, isolate reusable interactions, and avoid duplicating validation or workflow logic in browser code. Keep one connected hierarchy (Project → Scene → Shot): a persistent project context, scene navigation rail, ordered shot list and contextual shot editor. Generation, assets and history should be reachable in this same context as later phases connect their workflows; avoid separate CRUD destinations that force users to re-establish context.

#### Theme and visual system

The default appearance is a **monochrome dark-void theme**: near-black page backgrounds, subtly differentiated neutral surfaces, restrained grey borders, and high-contrast text. The visual reference is the clarity and density of Vercel and Notion, not a pixel-for-pixel reproduction.

The default is a starting preference, not a restriction. Users must be able to select another registered theme through the existing theme-selection mechanism. Theme choice must not require editing CSS or application code.

Keep customization simple and centralized:
- Define semantic CSS custom properties for canvas, surface levels, text hierarchy, borders, focus, status, spacing, typography, radii, shadows and motion.
- Use those tokens in shared layout and component styles; avoid per-page copies of theme values.
- Keep layout primitives small and predictable: page container, header, toolbar, panel, form controls and responsive grid.
- Use rounded corners, precise spacing and clear text hierarchy consistently.
- Restrict hover and focus motion to short, subtle transitions; preserve visible keyboard focus and honor `prefers-reduced-motion`.
- Let registered extension UI inherit semantic tokens and shared base styles without requiring extension-specific theme rewrites.
- Keep theme-specific overrides limited to tokens and genuine visual differences, not duplicated component implementations.


### Production ownership and future organizations

The current ownership boundary is one local production project, containing scenes, shots, assets and generation history. The product-facing term “production” maps to this project aggregate. Do not add an organization table as an empty wrapper while the application is local-first and does not implement team authentication. When collaboration is introduced, extend the model to Organization → Production → Scene → Shot. Organization should own membership, roles, shared settings and authorization policy; every production should have one owning organization, and project/media access must be scoped through that owner. Introduce this with authentication and authorization as a cohesive boundary.

## 7. Dependency and module rules

All new or substantially changed code must follow these constraints:

1. Each module has a clear responsibility and an explicit public surface.
2. Dependencies point toward stable contracts; infrastructure details do not leak inward.
3. Modules do not reach into another module's private state or storage.
4. No circular dependencies.
5. No god classes, oversized files, or unrelated logic grouped together.
6. Abstractions exist to protect real boundaries or enable meaningful testing—not merely to add layers.
7. Backend-specific protocols remain behind adapters.
8. Cross-module data contracts are explicit and versioned when compatibility requires it.
9. UI components coordinate presentation and user interaction; application rules live outside the UI.
10. A feature should be testable without loading a real model wherever its logic permits.

When adding a module, document its responsibility, owned data, public contract, dependencies, and test strategy.

## 8. CI and runtime validation

Existing GitHub Actions workflows already perform .NET build/format checks, application CI modes, and NUnit tests. Extend those workflows where possible rather than creating duplicate validation paths.

Ordinary CI must not:

- Download model weights.
- Rent or provision GPU hardware.
- Install a full inference stack just to test application logic.
- Depend on private credentials or a developer's local filesystem.

Use layered validation:

- Static checks and formatting.
- Unit tests for deterministic logic.
- Integration tests with fakes or lightweight test services at external boundaries.
- Explicit opt-in runtime tests for real ComfyUI, model files, GPU execution, and media export.

A green CI run does not establish that a specific model runs on a user's hardware. Report that limitation accurately.

## 9. Architecture decision rule

Before introducing a new service, project, database, queue, framework, or process boundary, document:

- The concrete problem it solves.
- Why the existing application or extension boundary is insufficient.
- Ownership and dependency direction.
- Runtime and operational cost.
- Failure and recovery behavior.
- Testing strategy.
- Alternatives considered.

Prefer the simplest design that preserves module boundaries and can meet the verified requirement. Avoid premature microservices and speculative platform abstractions.


## 10. Verified repository baseline

The detailed Phase 01 inventory is maintained in [Repository Baseline](REPOSITORY_BASELINE.md). It records the tracked-tree counts, exact project/toolchain configuration, generation UI composition, request-to-output flow, current persistence stores, CI commands, domain vocabulary and the initial inherited-name path inventory.

Key verified boundaries:

- The generation UI is composed from `Pages/Text2Image.cshtml`, `Pages/_Generate/GenerateTab.cshtml`, the shared Razor layout, `wwwroot/css` and `wwwroot/js/genpage`.
- Theme registration and extension-provided themes/scripts/styles/tabs are owned by `Core/WebServer.cs`.
- Generation requests enter through `WebAPI/T2IAPI.cs`, are orchestrated by `Text2Image/T2IEngine.cs`, scheduled through `Backends/BackendHandler.cs`, and saved through the session/user output path.
- User/session records, role configuration, output files and output metadata use separate persistence mechanisms. No application-wide schema migration framework was identified in the inspected code.
- The two existing Actions workflows build/format/check application startup and run NUnit tests. Their YAML has no explicit model-weight download step; no successful run was available for the inspected `dev` head, so CI success is not asserted.
- The new production domain remains separate from generation orchestration: Projects own Scenes and Shots; Assets represent imported/generated media; Generation Jobs/History associate operations and outputs with production entities.

The complete content/configuration audit and migration allowlist are recorded in [Inherited Identifier Audit and Migration Manifest](IDENTIFIER_MIGRATION.md). The audit explicitly preserves namespaces, assembly names, extension property sheets, ComfyUI categories, API/metadata identifiers, User-Agent and Docker data paths that act as compatibility contracts.

## Shared visual theme system

The web layer retains WebServer.RegisteredThemes as the source of truth for built-in and extension-provided themes. The shared Razor layout resolves a valid request override first, then the existing sui_theme_id cookie, and finally the built-in pas_void theme. It exposes the resolved theme ID on both the document root and body, plus light/dark mode on the body, so theme-specific tokens and component styles can be scoped without replacing the existing theme loader.

The Void theme is registered alongside all inherited themes and loads after the shared modern generation stylesheet. Its semantic surface, content, border, focus, status, spacing, radius, elevation and motion tokens map to the legacy CSS variables used by existing generation pages and extension UI. This compatibility mapping is transitional: new shared styles should consume semantic tokens, while existing theme-specific stylesheets remain independently selectable. See docs/THEMING.md for the registration and authoring contract.


## 5.1 Shared visual system and generation theme

The built-in `pas_void` theme is the default, while the existing theme registry, per-page `theme_override`, and `sui_theme_id` cookie continue to select alternate registered themes. Theme CSS is loaded after the shared site stylesheet, so theme-scoped rules can refine presentation without changing the generation page's markup or JavaScript contracts.

The Void stylesheet defines semantic surface, content, border, focus, state, spacing, radius, elevation and motion tokens. It maps those tokens to the legacy variables consumed by the inherited application, allowing existing controls and extension-provided UI to inherit the selected theme. New production UI should use the `studio-*` layout primitives rather than introducing page-specific color values.

Generation workspace overrides are scoped to `body[data-theme="pas_void"] #Text2Image`. They normalize tab navigation, input groups, form controls, action buttons, quick tools, image/model cards and splitters. Do not move these overrides into the global stylesheet: other registered themes must retain their own appearance. Preserve the existing generation DOM and event handlers when extending this layer.

The theme contract is guarded by `scripts/tests/test_visual_theme.py`, which checks theme registration and precedence, legacy theme retention, semantic token mapping, accessibility rules, reusable primitives and generation-component coverage. These are source-contract checks; they do not replace browser-based visual and interaction testing.


### Backend status and notification styling

The Void theme maps inherited backend lifecycle classes and status-bar/toast variables onto semantic success, warning, danger and neutral tokens. Backend health remains identifiable through both text and restrained border/surface differences; edit/delete/save controls use neutral styling rather than saturated legacy colors. Disabled controls retain a visible disabled state, and backend/notification controls receive explicit keyboard focus styling. Keep these mappings in the Void theme so other registered themes retain their established status palettes.


### Extension tab styling contract

The generation page exposes extension-owned tab headers inside `#toptablist` and extension tab bodies inside the shared `.tab-content` container. The Void theme styles the host tab list as a horizontally scrollable, non-wrapping navigation row, so extension tabs remain reachable on narrow viewports without compressing or hiding their labels. Active, hover and keyboard-focus states are shared with built-in tabs. Extension tab panes inherit the semantic token layer and must use the existing tab IDs/Bootstrap contracts; extensions should not replace the host tab container or inject global color overrides. Use the `studio-*` primitives for extension-owned page sections and scope any unavoidable component-specific rules beneath the extension's own root element.

### Generation composer, batch and output surfaces

The Void theme styles the existing parameter filter and advanced-options footer, prompt/negative-prompt composer, token counters, attachment previews, batch controls and settings popover, and image full-view/compare surfaces. These styles are scoped to the generation tab and preserve the Razor IDs, event-handler attributes, tab contracts and JavaScript-owned behavior. Contract tests inspect the GenerateTab partial alongside the host page so visual changes cannot silently drift away from the actual markup hooks.


### Rounded-surface visual constraint

The Void theme applies a shared rounded-corner contract to interactive controls, inputs, cards, backend status surfaces, dropdowns, popovers, modals, image/model tiles and the production layout primitives. Its radius scale is 8/12/16/20px; square-cornered UI surfaces are not part of this theme. Native checkbox, radio and range widgets retain their platform-specific affordances. Keep borders subtle and preserve explicit keyboard focus indicators.


### Bootstrap extension compatibility

The Void stylesheet supplies Bootstrap-compatible radius and border custom properties alongside the semantic token system. Bootstrap-backed extension controls and containers inherit the same rounded surfaces and low-contrast borders, while the registered-theme loader and extension CSS injection contracts remain unchanged.


### Theme isolation boundary

The selected theme ID is emitted on the document root. Void semantic and Bootstrap compatibility tokens are scoped to `html[data-theme="pas_void"]`; the reusable `studio-*` layout primitives are scoped to the matching body theme. This avoids leaking the default theme's colors, borders or rounded geometry into alternate registered themes.


## Production domain and application contracts

The production domain and application baseline is implemented under `src/Production/`. Domain and application services remain independent of Razor, HTTP, persistence implementations, ComfyUI classes, and model runtimes; the HTTP endpoint adapter is isolated in `Studio.Production.Web`.

```text
Razor / production HTTP endpoints
             |
             v
Production application services
      |                 |
      v                 v
Project repository   Generation dispatcher
      |                 |
      v                 v
Persistence adapter  Backend-specific adapters
      |
      v
ProductionProject aggregate
  |       |       |       |
Scenes  Assets  Jobs   Scene shots
```

`ProductionProject` is the aggregate root. It owns ordered scenes, project-scoped assets and generation history; each scene owns ordered shots. Aggregate child mutation is routed through the project root so project ownership, archive rules and timestamps are enforced in one place. Asset links reference project-owned assets by ID, allowing the same asset to be reused by multiple shots without duplicating ownership or storage records.

Identifiers are strongly typed GUID value types. Ordering is zero-based and contiguous after moves. Projects, scenes, shots and generation jobs have explicit lifecycle states and validated transitions. A project cannot be archived while jobs are queued or running; archiving cascades to its scenes and shots. Generation completion requires output asset IDs already registered in that same project.

Application ports live in `Studio.Production.Application`. `IProductionProjectRepository` defines aggregate reads, creation and optimistic-concurrency saves; adapters must apply `expectedVersion` atomically and raise `ProductionConcurrencyException` on stale writes. `IProductionGenerationDispatcher` accepts a backend-neutral request and returns an opaque dispatch reference. Engine protocols, node graphs, HTTP clients and process management belong in adapter implementations, not the domain.

Domain invariant failures expose stable `ProductionDomainException.Code` values. Application-level not-found and orchestration failures use `ProductionApplicationException.Code`; persistence conflicts have a dedicated concurrency exception. Async application and adapter contracts accept and forward `CancellationToken`. The project service uses .NET `TimeProvider` for deterministic timestamps and testability.

The project workspace HTTP adapter is implemented in `Studio.Production.Web.ProductionWorkspaceEndpoints` and mapped by the existing ASP.NET host. It exposes versioned list/create/detail/metadata-update/archive/activate operations under `/api/production/projects`. Every mutation requires a positive version and stale writes return HTTP 409. See [PRODUCTION_WORKSPACE.md](PRODUCTION_WORKSPACE.md) for route payloads and lifecycle behavior. The browser workspace is implemented as a separate `/Production` Razor page with isolated JavaScript and responsive rounded styling. It supports create/list/select/edit/archive and uses the API version token for all mutations. Archived-project restoration remains intentionally unavailable because current project archival cascades into scene/shot archival and a safe restore must preserve their prior lifecycle states. A concrete generation dispatcher remains outstanding. See [PRODUCTION_DOMAIN.md](PRODUCTION_DOMAIN.md) for the complete ownership, lifecycle and adapter contract.


## Production persistence adapter

The first durable production repository is implemented with the already-pinned LiteDB dependency. It stores one versioned aggregate document per project in the application's existing data directory under `Production/production.db`. The repository maps BSON documents to domain aggregates explicitly; LiteDB types and persistence documents do not enter the domain or application contracts.

The adapter persists stable IDs, project metadata, ordered scenes and shots, shot prompts/durations/asset links, project-owned asset metadata, generation settings snapshots, dispatch references, lifecycle state, progress, timestamps and output asset IDs. Media binaries remain outside the database and are referenced by opaque storage keys. A project aggregate is written in one LiteDB transaction.

The schema catalog uses a monotonic integer version. Version 1 is the initial production schema; startup applies the idempotent bootstrap migration and indexes. A database with a newer unsupported schema is rejected rather than downgraded. Versioned repository reads return the aggregate and its current version together. Saves require the caller's expected version, increment the stored version atomically and reject stale writes with `ProductionConcurrencyException`.

`ProductionPersistenceServiceCollectionExtensions.AddProductionPersistence` registers the repository and production application services against an explicitly supplied application data directory. The existing ASP.NET host registers the repository and application services during startup, using the existing `Program.DataDir`. When inherited `NoPersist` mode is enabled, the same services and project routes use `InMemoryProductionProjectRepository`; it deep-copies aggregates at repository boundaries and retains optimistic-concurrency behavior for the process lifetime only.


### Live generator to production execution bridge

The existing T2I engine remains the generation execution surface. A shot handoff adds stable production IDs to request extra metadata; the engine resolves the application-layer execution coordinator through the host service provider only when those IDs are present. The coordinator creates and starts a backend-neutral job, consumes throttled progress and accepted output callbacks, stores outputs through the media-storage port and finalizes the job. Optimistic-concurrency retries refresh aggregate versions after concurrent project edits. No production dependency is added to the ComfyUI backend protocol, and requests without production metadata are unchanged.


The object-builder fast path is also tracked: when its cleanup factor is zero and it returns the final image directly, the engine opens a production execution under `pas.object-builder`, registers the returned image and completes the job without fabricating a normal backend dispatch.
