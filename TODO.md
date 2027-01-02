# Development Roadmap

This roadmap is the ordered implementation plan for the repository's next stages. Work must follow the phase dependencies below. A later phase must not be started while its prerequisites are incomplete unless the project owner explicitly approves the exception.

> **GitHub Issues are enabled.** Each phase below links to its detailed GitHub issue. Execute phases in numerical order and respect their dependencies.

## Product direction and non-negotiable constraints

- Retain the existing generation interface and capabilities.
- Restyle that interface through a cohesive theme/layout system: colors, typography, spacing, borders, corner radii, surfaces and responsive behavior.
- Ship a monochrome dark-void theme as the default. Keep themes user-selectable; the default must not lock users into a single appearance.
- Make theme customization straightforward through a small, documented set of semantic tokens and reusable layout primitives.
- Add a separate production workspace supporting multiple independent projects.
- Each project must support scenes, shots, assets and generation history.
- Keep the existing modular-monolith architecture; do not introduce microservices without an explicit decision.
- Migrate repository-owned inherited product naming, including the test directory and project names.
- Do not use the repository codename excessively in namespaces, folders, classes, UI labels or internal identifiers. Prefer neutral, domain-specific names.
- Preserve upstream copyright, license, attribution, provenance, external APIs/protocols and downloaded dependencies.
- Keep work on branch `dev`. Never create feature branches or push agent changes to `main`.
- Ordinary CI must not download model weights or require GPU inference.

## Phase 01 — Repository baseline and migration inventory

**Issue:** [Phase 01 issue](https://github.com/the-mindful-dude/pas/issues/1).

**Goal:** Establish a verified technical baseline and implementation map before changing identifiers or adding production features.

### Tasks

- [x] Inspect the complete tracked repository tree on `dev`, including source, solution/project files, tests, scripts, workflows, resources and documentation (561 tracked entries; see [Repository Baseline](docs/REPOSITORY_BASELINE.md)).
- [x] Inventory inherited product naming across all 373 tracked text/configuration files (see [Inherited Identifier Audit](docs/IDENTIFIER_MIGRATION.md)).
- [x] Classify repository-owned identifiers separately from extension/runtime contracts, ComfyUI protocol identifiers, upstream documentation, translations and inherited presentation text; document safe targets and preservation rules.
- [x] Map the existing generation UI entry points, CSS/theme loading, layout composition and extension hooks.
- [x] Trace generation requests through orchestration, backend adapters, job lifecycle, output handling and persistence.
- [x] Identify existing persistence mechanisms and their migration constraints.
- [x] Inspect existing GitHub Actions workflows and document their actual build/test coverage.
- [x] Define the first-pass domain vocabulary: Project, Scene, Shot, Asset and Generation History.
- [x] Document module ownership and the boundary between the retained generation experience and the new production layer.
- [x] Update architecture documentation with verified findings and explicit non-goals.
- [x] Record lightweight validation commands that do not require model downloads or GPU access.

**Exit criteria:** The tracked-tree inventory is complete; inherited-name occurrences have a disposition; UI, backend and persistence boundaries are documented; architecture and CI constraints are verified.

**Depends on:** None.

## Phase 02 — Repository naming and test-structure migration

**Issue:** [Phase 02 issue](https://github.com/the-mindful-dude/pas/issues/2).

**Goal:** Remove inherited product-specific naming from repository-owned code and project structure without breaking behavior or erasing provenance.

### Tasks

- [x] Use the Phase 01 inventory as the migration manifest.
- [x] Define neutral naming conventions for repository-owned projects, namespaces, folders, assemblies and tests.
- [x] Rename the inherited test directory to `Tests/`.
- [x] Update solution and project references affected by the test-directory rename.
- [x] Rename the solution to `Studio.sln` and the server project file to `src/Studio.Server.csproj`, preserving the `SwarmUI` output assembly contract.
- [x] Update test namespace/base class and assembly identity, and neutralize the optional desktop assembly/title/product metadata.
- [x] Update the solution build workflow and NUnit test commands.
- [x] Update launch/build/install scripts, README, agent instructions, roadmap and architecture documentation.
- [x] Correct Linux and Windows bootstrap installers to clone the maintained PAS `dev` branch, validate prerequisites and guard existing install directories; add installer regression coverage.
- [x] Make the Linux .NET bootstrap idempotent and remove redundant ASP.NET Core runtime installations already included with the .NET SDKs; verify SDK presence before downloading the installer.
- [x] Retarget the server, NUnit project and optional Avalonia desktop shell to .NET 10; remove the out-of-support .NET 8 SDK from installers and CI; update framework documentation and installer regression coverage.
- [ ] Run the post-migration stale-reference audit against a complete checkout and review any remaining hits against the compatibility allowlist.
- [x] Add `scripts/audit_repository_names.py` with a narrowly scoped historical-manifest allowlist and wire it into CI/test execution.
- [x] Add isolated Python regression tests for clean trees, stale paths/content, historical-manifest exemptions, binary assets, BOM-marked Unicode text, tracked symlinks, staged-index content, missing worktree files, unmerged index entries and large streamed blobs; wire them into the build workflow.
- [x] Exercise genuine unmerged Git index stages and unusual tracked paths containing tabs, newlines and non-UTF-8 filesystem bytes.
- [x] Fail closed on malformed BOM-marked UTF-8, UTF-16 and UTF-32 text instead of silently skipping undecodable content.
- [x] Consolidate operational script implementations under `scripts/`, retain root and `launchtools/` compatibility entry points, and add a root `scripts/README.md` catalogue.
- [x] Add a local installation-footprint utility that measures tracked checkout bytes, Git metadata and existing runtime directories without installing or downloading dependencies.
- [x] Add regression coverage for footprint accounting, script layout and reuse of a system-wide .NET 10 SDK to avoid duplicate downloads.
- [x] Run NUnit explicitly in the primary CI build job after compiling the solution.
- [x] Migrate the server, tests and optional desktop shell to .NET 10 LTS; provision only the .NET 10 SDK in Linux/Windows installers and CI.
- [x] Verify the committed Git tree contains only the new solution/project/test paths and no old tracked paths (566 tracked entries; full checkout content audit still pending).
- [x] Review the migration scope; no generated files, runtime data, downloaded dependencies, model files or backend protocol identifiers were modified.
- [ ] Run the relevant solution build, test discovery and NUnit tests through CI; no Actions run is currently visible for `dev`.

**Exit criteria:** All unapproved repository-owned identifiers have been migrated; the test project is under `Tests/`; references resolve on case-sensitive filesystems; provenance and external contracts remain intact; relevant CI checks pass or blockers are documented.

**Depends on:** Phase 01.

## Phase 03 — Shared visual theme and layout system

**Issue:** [Phase 03 issue](https://github.com/the-mindful-dude/pas/issues/3).

**Goal:** Restyle the existing generation interface without replacing its information architecture or removing functionality.

### Tasks

- [x] Audit current CSS architecture, theme loading, component conventions and extension override points.
- [x] Define semantic design tokens for colors, surfaces, text, borders, focus, status, spacing, typography, radius and elevation.
- [x] Define reusable layout primitives for page containers, headers, panels, toolbars, forms and responsive grids in the Void theme stylesheet.
- [x] Establish a coherent default monochrome dark-void theme, with near-black page backgrounds, neutral layered surfaces, subtle grey borders and high-contrast text.
- [x] Keep the theme system user-selectable, reusing the existing theme registration/selection mechanism where practical; selecting another installed theme must not require code or CSS edits.
- [x] Normalize generation-workspace border radius, border weight, spacing, typography scale and control sizing through shared tokens.
- [x] Restyle shared generation UI components before introducing page-specific overrides, using theme-scoped overrides that preserve existing generation markup and behavior.
- [ ] Preserve all existing generation controls and workflows. (Prompt, parameter-filter, batch, attachment and image-view hooks are now explicitly covered by source-contract checks; browser interaction verification remains pending.)
- [x] Preserve keyboard focus visibility, contrast, semantic states and responsive behavior in the new Void theme.
- [x] Map the Void semantic tokens onto the legacy CSS variables consumed by existing extension UI; extension-specific visual verification remains pending.
- [x] Keep generation composer, batch, popover and image-view styles scoped beneath the Void generation tab; preserve existing markup IDs and event handlers.
- [ ] Avoid CSS duplication, uncontrolled specificity and broad selectors that break unrelated pages.
- [x] Document theme registration, semantic tokens, selector scoping and validation in docs/THEMING.md.
- [ ] Add visual or smoke checks where existing CI/browser infrastructure supports them.

**Exit criteria:** Existing generation functionality remains available; core surfaces use shared tokens; styling is consistent; keyboard and responsive behavior remain usable; extension compatibility is verified or documented.

**Depends on:** Phases 01 and 02.

## Phase 04 — Production domain contracts and application boundaries

**Issue:** [Phase 04 issue](https://github.com/the-mindful-dude/pas/issues/4).

**Goal:** Define the production model and application boundaries before implementing persistence or UI.

### Tasks

- [x] Define Project, Scene, Shot, Asset and Generation History domain entities/value objects.
- [x] Define stable typed identifiers and explicit project/scene/shot ownership rules.
- [x] Define project-scoped asset reuse through shot-to-asset links without duplicating asset ownership.
- [x] Define project, scene, shot and generation-job lifecycle states and transition validation.
- [x] Define contiguous zero-based ordering semantics for scenes, shots and shot asset links.
- [x] Define relationships between shot prompts/settings, generation jobs and output assets without backend-specific types in the domain.
- [x] Define application use cases and contracts for creating, reading, updating, archiving and organizing production data.
- [x] Define the repository/persistence boundary with atomic expected-version saves and a concurrency-conflict contract.
- [x] Define the generation-dispatch port separately from backend protocol and process adapters.
- [x] Define stable domain/application error codes, cancellation-token propagation and optimistic-concurrency expectations.
- [x] Reuse .NET TimeProvider, Task and CancellationToken conventions; document aggregate and adapter boundaries.
- [x] Add isolated NUnit tests for domain invariants, lifecycle transitions, ownership and application use cases.
- [x] Update architecture documentation and dependency diagrams.
- [ ] Execute the new NUnit tests and full .NET build in a usable checkout/CI run before closing this phase.

**Exit criteria:** Domain types contain no HTTP, UI, database or ComfyUI implementation details; ownership and aggregate boundaries are explicit; application contracts are testable without GPU/model dependencies; multiple independent projects are supported by the model.

**Depends on:** Phases 01 and 02. Phase 03 is independent of this phase.

## Phase 05 — Durable persistence and schema migrations

**Issue:** [Phase 05 issue](https://github.com/the-mindful-dude/pas/issues/5).

**Goal:** Persist projects and production records safely with explicit migrations and integrity constraints.

### Tasks

- [x] Inspect existing persistence options and select the already-pinned LiteDB 5.0.21 dependency as the smallest maintainable local-first fit; no new package is required.
- [x] Document the persistence decision, database location, backup expectations and forward-only upgrade policy.
- [x] Implement explicit aggregate mappings for Project, Scene, Shot, Asset metadata and Generation History.
- [x] Add deterministic schema version 1, idempotent bootstrap migration and rejection of unsupported newer schemas.
- [x] Enforce project ID uniqueness, aggregate ownership, scene/shot ordering and asset-reference integrity through the aggregate and rehydration boundary.
- [x] Implement a focused LiteDB project repository and separate persistence document mapper.
- [x] Register the repository and project/workspace/generation application services with the existing ASP.NET host, respecting the inherited `NoPersist` switch.
- [x] Persist each aggregate atomically in a LiteDB transaction; expose versioned reads, use expected-version checks and increment the version on successful saves.
- [x] Preserve archive as a retained lifecycle state; do not delete projects or media through this repository.
- [x] Keep media binaries outside the database and store only project-owned metadata and opaque storage keys.
- [x] Surface stable errors for unsupported schema, unavailable storage, failed reads/writes, duplicate projects and stale versions.
- [x] Add migration tests for an empty/version-zero schema, version-1 additive upgrade with legacy archived records, and rejection of a newer schema.
- [x] Add persistence integration tests using isolated temporary directories, including restart/re-hydration, full nested aggregate state, project isolation, duplicate IDs and stale-write conflicts.
- [x] Document backup, restore and data-directory behavior.
- [ ] Execute persistence tests and full .NET build in a usable checkout/CI run; validate real LiteDB behavior before closing the phase.

**Exit criteria:** Multiple projects and nested records persist across restarts; referential integrity is enforced; migrations are versioned and tested; user/runtime data is not overwritten; storage failures are reported without silently losing records.

**Depends on:** Phase 04.

## Phase 06 — Project workspaces and project management

**Issue:** [Phase 06 issue](https://github.com/the-mindful-dude/pas/issues/6).

**Goal:** Deliver the first production-facing workflow: users can create and manage multiple independent projects.

### Tasks

- [x] Define the initial project workspace API route structure under `/api/production/projects`, separate from the retained generation page.
- [x] Implement project creation with required-name domain validation and optional description.
- [x] Implement versioned project listing with scene, shot, asset and generation-history counts.
- [x] Implement project detail reads with ordered scene summaries.
- [x] Implement rename and description editing as one atomic expected-version update.
- [x] Implement project archival with expected-version validation, retention of nested records and exact nested lifecycle snapshots.
- [x] Implement versioned project restoration in the application service, HTTP API and browser workspace; hide restore for legacy archived records without recoverable snapshots.
- [x] Add persistence regression coverage for restart-safe restoration of active projects, completed scenes, approved shots, shots whose lifecycle changed after scene completion, and independently archived nested records; verify version-1 archived projects remain non-restorable rather than inventing state.
- [x] Add browser-client restore coverage with optimistic version headers and refreshed project details.
- [x] Define and implement safe restoration with persisted pre-archive project, scene and shot lifecycle snapshots; independently archived nested records remain archived, and legacy records without snapshots cannot be restored.
- [x] Implement a dedicated `/Production` browser workspace with loading, empty, error and populated states.
- [x] Define deletion safeguards: expose no hard-delete endpoint or UI until asset/history reference checks, media retention policy and explicit destructive confirmation exist; archive retains project records and media references.
- [x] Resolve every project-scoped query and command by stable project ID; no ambient project selection is used by the API.
- [x] Implement browser project switching by stable project ID and fetch the selected aggregate on every switch.
- [ ] Execute the authored Kestrel HTTP-host integration tests against the durable LiteDB repository and verify multi-project isolation in a full .NET 10 checkout.
- [x] Expose scene/shot/asset/generation counts and recent aggregate update time in project summaries.
- [x] Apply semantic surfaces, responsive layout, visible focus states, reduced-motion handling and rounded geometry to the browser workspace.
- [x] Add application/repository regression tests for detached aggregate isolation, nested ID preservation, cancellation and optimistic concurrency.
- [x] Add browser-client Node tests for create/edit/archive, project switching, stale-write recovery and safe text rendering; wire them into the primary build/check workflow.
- [x] Add ASP.NET endpoint integration tests using an ephemeral Kestrel host and in-memory repository; execute them in CI when a .NET 10 checkout/runtime is available.
- [ ] Add real browser automation and visually inspect desktop/mobile layouts in a browser.
- [x] Document API routes, version contract, persistence modes and production data location.

**Exit criteria:** Users can create and maintain multiple projects; switching never leaks or mutates another project's data; lifecycle operations respect retention rules; production workspaces are distinct from but integrated with the retained generation interface.

**Depends on:** Phases 04 and 05; Phase 03 shared styling should be available.

## Phase 07 — Scene and shot organization

**Issue:** [Phase 07 issue](https://github.com/the-mindful-dude/pas/issues/7).

**Goal:** Implement the project hierarchy: each project contains scenes, and each scene contains ordered shots.

### Tasks

- [x] Implement scene creation, editing, reordering and non-destructive archival; reject reordering archived scenes and defer hard deletion until retention/reference safeguards are implemented.
- [x] Implement shot creation, editing, reordering and non-destructive archival within a scene; reject reordering archived shots and archiving scenes/shots with queued or running generation jobs; defer hard deletion for retention safeguards.
- [x] Add production-relevant scene descriptions and shot creative briefs, positive/negative prompts and optional duration with documented semantics.
- [x] Implement connected project workspace navigation into a full-width selected-project view, scene rail, ordered shot list and contextual shot editor; keep project selection/create as a separate entry view.
- [x] Provide empty, validation, loading, error, archived and concurrency-conflict states across the hierarchy.
- [x] Persist stable zero-based contiguous scene and shot ordering through expected-version aggregate saves.
- [x] Prevent shots from being attached to scenes in another project; validate all nested identifiers through the supplied project aggregate.
- [x] Keep shot prompts, briefs and duration backend-neutral; defer generation engine settings to Phase 09.
- [x] Add a contextual shot-to-existing-generator handoff that pre-fills positive/negative prompts, retains project/scene/shot identity for return navigation, and requires explicit user confirmation before generation.
- [x] Preserve stable scene/shot IDs and existing asset/history references when records are archived or reordered.
- [x] Add domain/application regression coverage for ownership, ordering, lifecycle and archive restrictions; add a real HTTP-host integration test covering create/edit/reorder/archive, stale versions and cross-project references (authored; execution pending).
- [x] Update production workspace and architecture documentation with the connected information architecture and route contracts.

**Exit criteria:** Projects contain multiple scenes; scenes contain multiple shots; ownership and ordering are enforced and persisted; the Project → Scene → Shot hierarchy is navigable; history and asset references remain valid.

**Depends on:** Phases 05 and 06.

## Phase 08 — Project asset library and media references

**Issue:** [Phase 08 issue](https://github.com/the-mindful-dude/pas/issues/8).

**Goal:** Provide a project-aware asset library for generated and imported media, with safe file handling and durable metadata.

### Tasks

- [x] Define supported initial asset categories and metadata fields: image/video/audio classification, detected MIME type, sanitized filename, SHA-256, opaque key and source-job provenance.
- [x] Implement streamed media ingestion with signature-based format validation, a 256 MiB limit, generated storage keys and path traversal protection.
- [x] Define storage layout under `Production/Media`, stable asset IDs and collision-safe random filenames.
- [x] Implement asset metadata persistence and project ownership through the existing versioned project aggregate.
- [x] Expose project-scoped asset summaries newest-first with stable IDs, detected media metadata, source-job provenance and content URLs while keeping opaque storage keys out of browser summaries.
- [x] Implement the integrated asset library UI with filename/type/origin filtering, lazy image previews, native video/audio playback, and open/download actions.
- [x] Add versioned media import from the project workspace; automatically attach imports as shot references when a scene and shot are selected, otherwise retain them at project level.
- [x] Add generated/imported asset duplicate detection using media kind and verified SHA-256, with advisory grouping only and no automatic deletion.
- [x] Support project-owned asset registration and optional scene/shot association; shot usage is explicit.

- [x] Implement versioned asset removal with domain-level shot-link and immutable generation-output reference checks; expose explicit shot detachment before removal.
- [x] Reconcile aged unreferenced media during durable startup with a seven-day grace period; project-referenced media (including archived projects) is never removed.
- [x] Reclaim only strictly named, inactive upload temporary files older than the same seven-day grace period; retain recent, actively locked, malformed and unrelated files, and report reclaimed bytes/failures.
- [x] Add read-only project media integrity inspection for missing files, unreadable storage, unsupported signatures, SHA-256 mismatches and media-type metadata mismatches; expose per-asset findings in the workspace without automatic repair.
- [x] Classify POSIX/Windows disk-full write failures separately from upload-stream errors; preserve the original failure while attempting temporary-file cleanup and return HTTP 507 with actionable retry guidance.
- [x] Return HTTP 507 when multipart/archive request buffering cannot use the operating-system temporary volume.
- [ ] Add interrupted-import recovery beyond conservative orphan cleanup and exercise disk-full behavior on actual constrained filesystems in CI.
- [x] Add regression coverage for traversal keys, unsupported/empty formats, detected media types, hash/readback, project isolation, rollback after stale metadata commits, conservative startup orphan cleanup, reference-safe deletion, stale-version protection, duplicate grouping and media integrity classification (authored; runtime execution pending).
- [x] Add workspace source-contract, Node interaction and HTTP integration coverage for asset inventory, media previews, filtering, duplicate grouping, versioned removal, shot detachment and integrity verification; run the full test suites in a .NET-capable CI environment remains pending.
- [x] Document media storage, backup boundary and cleanup behavior.

**Exit criteria:** Assets are discoverable within the correct project; binaries and metadata are separated; paths cannot escape managed storage; references remain valid; multiple projects remain isolated; CI does not require large media or model files.

**Depends on:** Phases 05, 06 and 07.

## Phase 09 — Generation jobs, shot associations and production history

**Issue:** [Phase 09 issue](https://github.com/the-mindful-dude/pas/issues/9).

**Goal:** Connect existing generation capabilities to production records so generation can be initiated from or associated with a project/scene/shot and outputs remain traceable.

### Tasks

- [x] Map the production generation request and job lifecycle to backend-neutral application/domain contracts and a dispatch request mapper.
- [x] Implement durable production-aware orchestration associating generation jobs and outputs with selected projects, scenes and shots; the shot-to-generator prompt handoff and project-scoped lifecycle API are implemented.
- [x] Keep backend-specific request translation behind the generation dispatch adapter boundary; the live T2I engine adapter now connects backend selection, callback tracking and managed output ingestion.
- [x] Preserve the existing generation interface and workflows; the current generator remains the execution surface.
- [x] Capture reproducibility metadata where available: prompt, settings, backend/model identifiers and timestamps.
- [x] Implement project-scoped durable job lifecycle APIs for dispatch reference, start, monotonic progress, cancellation, failure and completion.
- [x] Connect the live generator callback lifecycle to durable production job creation, backend dispatch correlation, throttled progress updates, output ingestion and terminal success/failure/cancellation transitions; preserve non-production generation requests.
- [x] Track the pre-backend object-builder fast path as its own production job and ingest its final image without fabricating a normal backend selection.
- [x] Register generated output asset metadata and atomically attach completed job outputs to their originating shot.
- [x] Add a backend-facing output ingestion coordinator that stores bytes and registers job-linked assets using a stable project/job/output identity.
- [x] Persist backend output provenance (job ID) directly on each asset record (schema v3).
- [x] Implement storage-backed media ingestion with safe paths, atomic writes, signature validation and project-scoped content retrieval.
- [x] Add deterministic storage identities for backend outputs so repeated callbacks reuse the same file and reject changed bytes/format.
- [x] Support project-level generation history with scene/shot context and navigation back to the originating shot.
- [x] Add project-scoped generation-history query API with scene/shot/status filters, bounded text search, stable newest-first ordering and capped pagination.
- [x] Add server-backed workspace text search across engine, prompts, dispatch references and failure details, plus lifecycle-status and scene/shot filtering.
- [x] Load generation history incrementally from the bounded query endpoint; exclude the unbounded job collection from project-detail responses while retaining the response field for compatibility.
- [x] Preserve durable job history when users navigate away or close the workspace; lifecycle updates are persisted independently of browser state.
- [x] Define behavior for jobs without project/shot context and for legacy generation records.
- [x] Make output registration and completion retries idempotent: source-job/storage-key identity returns the existing asset, conflicting metadata is rejected, and duplicate completion with the same output set is a no-op.
- [x] Add fake-backed application and domain coverage for job lifecycle, project-owned output registration, shot association and callback retries without real inference.
- [x] Bound live output callback buffering with backpressure, serialize queue closure against callbacks, and fail/propagate a missing-output completion instead of reporting a false success.
- [x] Reconcile queued/running generation jobs on durable-host startup: complete jobs with registered source-job outputs, fail jobs interrupted before durable output, retry optimistic-concurrency conflicts and keep repeated recovery idempotent.
- [x] Add real Kestrel HTTP integration coverage for project/scene/shot mutations, stale versions, cross-project ownership, generation-history filters and durable LiteDB restart with persisted job-to-shot references.
- [ ] Execute the HTTP integration suite, full NUnit/Python/Node suites, startup recovery and concrete generator callback bridge with a .NET-capable runtime; output identity and aggregate concurrency retries are implemented in the execution coordinator.
- [x] Document the generation-to-production lifecycle, callback retry semantics and backend limitations.

**Exit criteria:** Generation can be initiated from or explicitly associated with a production shot; jobs have clear ownership and lifecycle state; outputs are discoverable assets linked to their source job; existing generation remains usable; CI tests require no GPU or model downloads.

**Depends on:** Phases 04–08 and the Phase 01 backend lifecycle inventory.

## Phase 10 — End-to-end production workflow and release readiness

**Issue:** [Phase 10 issue](https://github.com/the-mindful-dude/pas/issues/10).

**Goal:** Harden the integrated workflow and prepare an independently maintained release without discarding inherited history or legal obligations.

### Tasks

- [x] Implement versioned .pasprod project export/import, packaging the full aggregate and registered media while preserving stable production IDs and regenerating destination-local storage keys.
- [x] Validate archive format/version, paths, duplicate/unexpected entries, manifest bounds, media signatures, lengths and SHA-256 digests; reject conflicting project IDs and compensate newly stored media on failed import.
- [x] Add project workspace export/download and archive import controls, automatically opening a successfully imported production.
- [x] Document archive contents/exclusions and recommend Organization → Production → Scene → Shot as the future collaboration hierarchy without adding premature organization/authentication tables.
- [ ] Execute portable archive round-trip, tamper/rollback, workspace Node and full NUnit/Python suites in .NET-capable CI.
- [ ] Review the complete Project → Scene → Shot → Generation Job → Asset workflow end to end.
- [ ] Add contextual navigation between projects, scenes, shots, assets and generation history.
- [ ] Add search/filtering where justified and enforce project-scoped results.
- [ ] Audit project isolation across queries, commands, routes and media access.
- [ ] Review concurrency for simultaneous edits, reordering and long-running generation jobs.
- [ ] Add recovery behavior for interrupted operations and missing media references.
- [ ] Review accessibility, responsive behavior, loading/error/empty states and visual consistency.
- [ ] Add end-to-end smoke tests using fakes or deterministic fixtures.
- [ ] Review path validation, untrusted metadata, file ingestion and output access.
- [ ] Review performance for large project lists, scene/shot collections and asset libraries.
- [ ] Update user, architecture, development and troubleshooting documentation.
- [ ] Define versioning and release-note conventions for independently maintained releases.
- [ ] Audit inherited releases/tags and document which are historical versus independently maintained.
- [ ] Do not delete inherited releases or tags without explicit owner approval.
- [ ] Produce a release checklist covering artifacts, licenses, dependency notices, known limitations and rollback/recovery.
- [ ] Run the available CI suite and record checks that still require local hardware/runtime.

**Exit criteria:** The complete production workflow works with multiple independent projects; cross-project access is prevented and tested; generation history and assets are traceable; generation UI remains available; CI and documentation are coherent; release history distinguishes inherited releases from independent releases.

**Depends on:** Phases 01–09.

---

## Execution and issue-tracking rules

- One GitHub issue exists per phase, created in numerical order; keep the issue URL synchronized with the phase entry above.
- Each issue must contain the phase objective, detailed scope, task checklist, acceptance criteria, dependencies, explicit non-goals and validation expectations.
- Add the issue's canonical URL to the matching phase above.
- Work on only the current eligible phase unless the project owner explicitly approves parallel work.
- Before implementation, update the issue to in progress using the configured GitHub Projects status; if no project board is configured, use the `status: in-progress` label when available and post a progress comment.
- Update the issue as milestones are completed and whenever scope, blockers or risks change.
- Mark blocked work clearly and explain the blocker.
- On completion, record exact changed areas, validation commands/results and remaining limitations. Close only when acceptance criteria are met.
- Keep all repository changes on `dev`; `main` promotion is exclusively the project owner's decision.
