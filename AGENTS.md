# PAS Agent Instructions

These instructions apply to every automated or human contributor working in Personal AI Studio (PAS). Read this file before inspecting or changing code. The project-specific policies in [docs/DEVELOPMENT_POLICY.md](docs/DEVELOPMENT_POLICY.md) are normative and take precedence over generic coding preferences.

## 1. Project identity and authority

PAS (Personal AI Studio) is an independently maintained project built on the SwarmUI codebase. It is intended to evolve into a local-first AI media production studio while retaining and respecting the useful capabilities inherited from SwarmUI.

- The repository is `the-mindful-dude/pas`.
- The only development branch is **`dev`**.
- Do not create branches named `dev/*`, `feature/*`, `fix/*`, or any other agent work branches.
- All PAS development changes must target `dev`. Never commit or push agent changes to `main`.
- Treat `main` as the stable/release line. Only the project owner decides when and how `dev` is promoted to `main`.
- The project owner is the final authority on product direction, scope, and acceptance.
- AI-assisted and agentic development is permitted in PAS under these rules and the project owner's review. The inherited upstream restriction on AI-authored contributions does not govern PAS-maintained work.

## 2. Mandatory engineering principles

These are requirements, not suggestions.

### 2.1 Separation of concerns

- Give each module, class, service, and function one clear responsibility.
- Keep presentation, application orchestration, domain rules, infrastructure, backend adapters, and media processing separate.
- Do not place unrelated logic in one file or create god classes, god services, or god components.
- Keep files cohesive. Split a file when it contains multiple independently understandable responsibilities.
- Keep orchestration thin: coordinate dedicated components rather than implementing every operation in the coordinator.
- Put reusable logic in a named, appropriately scoped module instead of duplicating it or hiding it in UI event handlers.

### 2.2 Module boundaries and dependency direction

- Define clear ownership for each module: what it does, what it owns, and what it must not know about.
- Prefer explicit interfaces/contracts at genuine boundaries, especially between the application and external generation backends, storage, media tools, and UI.
- Dependencies should point inward toward stable application/domain contracts. Infrastructure and backend-specific implementations should depend on those contracts, not the reverse.
- Do not introduce circular dependencies or reach into another module's private implementation.
- Communicate across module boundaries through explicit APIs, interfaces, messages, or well-defined data contracts.
- Keep backend-specific details behind adapters. Do not leak ComfyUI-specific types into unrelated application or presentation code unless the feature is explicitly ComfyUI-specific.
- Use dependency injection and existing project conventions where appropriate. Avoid hidden global state and service-locator patterns.

### 2.3 Abstraction and complexity control

- Introduce an abstraction when it protects a real boundary, isolates an external dependency, enables meaningful testing, or supports a demonstrated variation.
- Do not create speculative frameworks, generic factories, wrapper-on-wrapper layers, or interfaces with only one trivial implementation and no meaningful boundary.
- Prefer composition and small focused components over deep inheritance.
- Keep public APIs small, explicit, documented, and stable.
- Do not duplicate business rules across the UI, API, and backend adapters.

### 2.4 Maintainability and correctness

- Prefer readable, explicit code over clever or compressed code.
- Handle errors at the layer that can make a meaningful decision. Preserve useful context in logs and user-facing errors; never silently swallow failures.
- Validate external input at boundaries. Apply safe path handling, authorization checks where relevant, and least-privilege defaults.
- Avoid blocking work on request/UI threads. Use asynchronous operations and cancellation where supported and appropriate.
- Consider resource cleanup, process lifetime, concurrency, retries, and partial failure for long-running generation jobs.
- Do not introduce unnecessary dependencies, background services, telemetry, network calls, or automatic downloads.
- Never commit secrets, credentials, personal data, generated media, model weights, caches, or machine-specific configuration.

## 3. Required change workflow

1. Read this file and the relevant sections of [docs/DEVELOPMENT_POLICY.md](docs/DEVELOPMENT_POLICY.md).
2. Inspect the existing implementation and nearby tests before designing a change. Search for established utilities, abstractions, and conventions before adding new ones.
3. Identify the owning module, its public contract, dependencies, and affected callers.
4. For non-trivial work, state the intended scope and implementation approach before editing.
5. Make cohesive changes on `dev` only. Do not mix unrelated fixes or perform opportunistic repository-wide refactors.
6. Add or update tests at the narrowest useful level. Update documentation when behavior, configuration, architecture, or developer workflow changes.
7. Validate with the lightest relevant checks available. Use GitHub Actions for builds and tests that require the project toolchain. Do not claim a check passed unless its result was observed.
8. Review the final diff for scope, accidental generated files, secrets, broken links, and consistency with these rules.
9. Report exactly what changed, why, which checks ran, their outcomes, and any unverified behavior or follow-up decisions.

Do not declare a task complete merely because files were edited. A change is complete when its acceptance criteria are met and its validation status is stated accurately.

### 3.1 GitHub issue lifecycle (mandatory)

- Every non-trivial task must be associated with its corresponding GitHub issue before implementation begins. Use the ordered implementation plan in `TODO.md`; do not start a later phase while its declared prerequisites remain incomplete unless the project owner explicitly authorizes it.
- At the start of work, update the issue to an in-progress state. Prefer the repository's GitHub Projects status field when a project board is configured; otherwise apply the `status: in-progress` label when available and post a concise progress comment identifying the scope being started.
- Keep the issue current throughout implementation: comment when scope, blockers, risks, or expected completion change; update checklists when meaningful milestones are completed; and keep the issue's status synchronized with actual work.
- When work is blocked, mark or label it as blocked where supported and explain the blocker in an issue comment. Do not leave an issue marked in progress when no work is actively being performed.
- On completion, summarize implementation, tests/checks and their exact outcomes, remaining limitations, and documentation updates in the issue. Close the issue only when its acceptance criteria are satisfied; otherwise leave it open and state what remains.
- If a task reveals that the issue's scope or acceptance criteria are incorrect, update the issue before expanding implementation. Do not silently broaden scope.

## 4. Repository architecture and ownership

PAS currently inherits a modular monolithic application structure. Preserve its existing boundaries and improve them incrementally; do not convert the application to microservices without an explicit architectural decision.

Key areas documented by the inherited codebase:

- `src/*.cs`: core C# server and application code.
- `src/Pages/`: Razor Pages and server-rendered UI.
- `src/wwwroot/js/`: browser-side JavaScript.
- `src/wwwroot/css/`: browser styles and themes.
- `src/WebAPI/` and related API areas: HTTP API implementation (verify exact ownership in the current tree before editing).
- `src/BuiltinExtensions/`: extensions shipped with the application.
- `src/Extensions/`: externally installed extensions; do not modify unless the task explicitly targets a specific extension.
- `src/BuiltinExtensions/ComfyUIBackend/ExtraNodes/`: Python code maintained by this repository for ComfyUI integration.
- `dlbackend/` and downloaded upstream backend/node folders: dependency/reference material; do not modify or vendor local changes into these directories.
- `Tests/`: repository-owned NUnit tests for isolated C# logic. The inherited `SwarmUITests/` name is scheduled for migration; verify the current tree until that migration is complete.
- `Desktop/`: optional Avalonia desktop shell embedding the web application in a native WebView. It is not the generation server and its current entry point expects the web server to be available at a URL.
- `docs/`: user and developer documentation. Keep PAS-specific guidance distinct from inherited SwarmUI usage instructions.
- `docs/APIRoutes/`: autogenerated API route documentation; do not edit manually.
- `Data/`, `Models/`, `Output/`: runtime/user data. Never modify, delete, or commit their contents.
- `src/bin/`, `src/obj/`, `.vs/`, `.git/`: generated or Git-managed state; never edit or commit their contents.

Always inspect the actual current directory tree before relying on a path listed here. This map is a guide, not a guarantee that every optional directory exists in every checkout.

## 5. Naming, identity, and inherited-code migration

- User-facing product language should use the product's eventual neutral identity. Do not repeat the repository codename in every namespace, class, folder, UI label, or internal identifier; use concise domain-specific names.
- Remove inherited product-specific naming from repository-owned files, folders, namespaces, project names, workflow identifiers, test assemblies, documentation headings, and UI strings as each area is deliberately migrated. Example: rename `SwarmUITests/` to `Tests/` and update every solution, project, workflow, script, namespace, and documentation reference in the same change.
- Do not perform blind global search-and-replace. Classify each occurrence first: repository-owned identifier, upstream attribution/license/provenance, external API/protocol name, compatibility contract, downloaded dependency, or user data.
- Preserve names that are required for upstream attribution, license notices, third-party components, external APIs, compatibility, or untouched downloaded dependencies. Do not modify downloaded backend checkouts or runtime data to achieve naming consistency.
- Keep rename commits focused and mechanically verifiable. Include a reference inventory, update all affected callers/configuration, and add compatibility handling only where a real persisted-data or external-contract migration requires it.
- Avoid introducing new repository-owned names containing the inherited product name unless a documented compatibility boundary requires it.

## 6. Upstream compatibility and change containment

- PAS is independently maintained, but the inherited SwarmUI code remains the foundation. Preserve upstream functionality unless a deliberate PAS requirement justifies changing it.
- Prefer an extension or a separate PAS-owned module when it can meet the requirement cleanly. Modify core code only when the behavior genuinely belongs in core or no stable extension boundary exists.
- Do not edit downloaded upstream repositories or generated backend checkouts. Implement integrations through supported extension points, adapters, or PAS-owned code.
- Preserve upstream license notices, copyright notices, attribution, and third-party license obligations. Do not relicense inherited code or remove provenance.
- Do not assume upstream internals are stable APIs. Verify implementation details before depending on them.

## 7. Language and style rules

Follow the local conventions of the code being changed. Do not use a formatting cleanup as an excuse to rewrite unrelated legacy code.

### C# and .NET

- The current solution targets .NET 8 and uses C# 12 conventions. Confirm project target frameworks before relying on newer language/runtime features.
- Use explicit types in core code where that is the established convention; do not introduce `var` into areas that prohibit it.
- Use full braces for control-flow blocks.
- Add XML documentation to public APIs and follow the existing field/property documentation conventions in the surrounding code.
- Reuse established project utilities and dependency-injection patterns before implementing alternatives.
- Keep nullable behavior, async flow, cancellation, and disposal semantics explicit.

### JavaScript and browser code

- Preserve the conventions of the existing area. In legacy SwarmUI files, `let`, standard `for` loops, braced blocks, and documented functions are established conventions; do not mass-modernize legacy files.
- For new code, prefer cohesive classes/modules and encapsulated state over unrelated global functions.
- Reuse established helpers (including `genericRequest`, `createDiv`, and `escapeHtml` where applicable) rather than bypassing project conventions.
- Escape untrusted content and avoid unsafe HTML insertion.
- Maintain compatibility with current Chrome, Firefox, Safari, Android Chrome, and iOS Safari.

### Python

- Restrict repository-owned Python changes to explicitly owned integration code, principally `src/BuiltinExtensions/ComfyUIBackend/ExtraNodes/`, unless the task states otherwise.
- Follow ComfyUI node conventions where applicable, keep dependencies explicit, and do not modify downloaded upstream Python code.
- Do not add heavyweight packages to CI unless the validation requires them and the cost is justified.

### Shell, YAML, JSON, and configuration

- Quote paths and variables safely; use strict error handling where compatible with the script's purpose.
- Validate configuration and provide actionable errors. Do not store secrets in tracked configuration.
- Keep GitHub Actions permissions minimal, pin third-party actions to reviewed versions/SHAs where practical, and avoid privileged workflows on untrusted pull requests.

## 8. Build, test, and validation rules

- The solution includes the main server, NUnit tests, and the optional Desktop project. Check the exact solution and workflow configuration before changing build commands.
- Existing CI workflows already build/check the solution, run application CI modes, and run NUnit tests. Improve or extend them rather than creating duplicate jobs.
- GitHub Actions must not download model weights or provision a GPU for ordinary code validation.
- Separate fast static checks from tests that require large dependencies, external services, or real inference.
- Unit-test domain/application logic without requiring a GPU wherever possible. Use fakes at genuine external boundaries.
- Integration tests must clearly identify their prerequisites and must not silently turn into expensive model downloads.
- Static reasoning is not a test result. Clearly distinguish checks that ran, checks that were skipped, and behavior that still requires a local runtime.
- Never modify launchers, installers, or dependency bootstrap logic casually. Such changes require focused review and explicit regression coverage.

## 9. Files and runtime data that must remain untouched

Never inspect-and-rewrite, delete, move, or commit user runtime content from:

- `Data/`
- `Models/`
- `Output/`
- downloaded backend directories such as `dlbackend/`
- generated build output such as `src/bin/` and `src/obj/`

Do not create sample secrets or real user data in tests. Use temporary fixtures and clean them up.

## 10. Documentation and communication

- Keep `README.md`, `AGENTS.md`, `CONTRIBUTING.md`, and architecture/development documents consistent.
- Document decisions and rationale, not just file names or implementation trivia.
- Use clear names and explicit acceptance criteria for planned work.
- In completion reports, list changed files, behavior/decisions, validation performed and results, known limitations, and questions requiring owner input.
- Ask before making irreversible, externally visible, security-sensitive, licensing, or major architectural decisions.

## 11. Definition of done

A change is not done until:

- It has a clear responsibility and respects module boundaries.
- It does not introduce unnecessary coupling, duplicated rules, or speculative abstraction.
- Relevant tests and documentation are updated.
- Relevant automated checks have been run or explicitly marked as pending.
- The diff contains no generated artifacts, runtime data, secrets, or unrelated formatting churn.
- The final report accurately describes what was and was not verified.
