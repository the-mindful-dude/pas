# PAS Development Policy

**Status:** Active  
**Applies to:** All PAS-maintained code, documentation, automation, and AI-assisted development  
**Authority:** The project owner is the final approver of product scope, architecture, and releases.

This policy defines how Personal AI Studio (PAS) is designed, implemented, tested, and maintained. It is intentionally strict about architecture and code quality while allowing incremental improvements to the inherited SwarmUI codebase.

## 1. Product and engineering principles

PAS is intended to become a free, local-first AI media production studio. Engineering decisions must support:

- Local operation as the primary deployment model.
- No mandatory paid API, subscription, hosted inference provider, or cloud GPU.
- Explicit user control over large downloads, model weights, compute use, and storage.
- Reliable image, video, and audio production workflows as capabilities are introduced.
- Reproducible outputs and traceable assets.
- Maintainable software that can evolve without accumulating tightly coupled code.

Do not turn these goals into claims of current functionality until the relevant implementation exists and has been verified.

## 2. Repository and branch governance

The repository is `the-mindful-dude/pas`.

- The single long-lived development branch is **`dev`**.
- All PAS-maintained implementation and documentation work must target `dev`.
- Never create `dev/*`, `feature/*`, `fix/*`, or other work branches in the PAS repository.
- Automated agents must not commit to or push to `main`.
- `main` is the stable/release line. Only the project owner decides when to promote `dev` to `main`.
- Do not force-push, rewrite branch history, delete branches, or change repository settings without explicit owner approval.
- Do not create GitHub issues, milestones, labels, releases, or project boards unless they are part of the task the owner approved.

## 3. Architecture rules

PAS currently inherits a modular monolithic application. Preserve this deployment model unless a verified requirement justifies a separate process or service.

### 3.1 Separation of concerns

Every module and class must have a clear, cohesive responsibility.

Separate at least these concerns when the feature requires them:

- Presentation and interaction.
- Application orchestration and use cases.
- Domain rules and domain data.
- Persistence and filesystem access.
- Backend and external-tool integration.
- Media processing and encoding.
- Configuration and process lifecycle.

Do not put an entire feature into one large file, controller, page, service, or component. UI handlers should delegate to application logic rather than contain business workflows.

### 3.2 Module boundaries

Before implementing a feature, identify:

- The module that owns the behavior.
- The data and invariants owned by that module.
- Its public API or contract.
- Its allowed dependencies.
- The modules that consume it.
- How it will be tested independently.

A module must not manipulate another module's private state or bypass its public contract. Avoid circular dependencies and hidden cross-module coupling.

### 3.3 Dependency direction

- Keep domain rules independent of frameworks, storage engines, model runtimes, and backend protocols.
- Application services coordinate domain behavior through explicit contracts.
- Infrastructure implements contracts and adapts external systems.
- Presentation depends on application-facing contracts, not on low-level backend implementation details.
- Backend-specific code belongs behind a backend adapter or an appropriately scoped extension.

This is a target for new code and changed areas. Do not attempt a broad rewrite of inherited legacy code solely to make the entire repository conform at once.

### 3.4 Abstraction discipline

Use an interface, adapter, factory, or strategy when it isolates a real external boundary, protects a stable contract, enables meaningful testing, or supports a demonstrated implementation variation.

Do not add abstractions solely because a pattern exists. Avoid:

- One-implementation interfaces with no meaningful boundary or test seam.
- Multiple layers that only forward arguments.
- Generic frameworks for a single concrete use case.
- Deep inheritance trees.
- Service locators and hidden global registries.
- Speculative plugin systems before there is a real extension requirement.

Prefer composition and small, explicit components.

### 3.5 Avoiding spaghetti code

The following are unacceptable in new or substantially rewritten code:

- God classes, god services, god controllers, and god UI components.
- Large functions that mix validation, orchestration, persistence, I/O, and presentation.
- Shared mutable global state without a documented and justified lifecycle.
- Circular imports or project references.
- Duplicated business rules in multiple layers.
- Unbounded background work or unmanaged child processes.
- Catch-all exception handling that hides failures.
- Implicit filesystem paths or configuration with unclear ownership.
- Cross-module access to internal implementation details.

If a change makes a file or module harder to understand, split responsibilities before adding more functionality.

## 4. Implementation standards

### 4.1 Design before editing

For non-trivial work, write down a short implementation plan before editing:

1. Problem and acceptance criteria.
2. Owning module and responsibilities.
3. Data contracts and dependency direction.
4. Files/modules expected to change.
5. Tests and validation plan.
6. Risks, compatibility considerations, and unresolved questions.

Inspect nearby code and existing utilities first. Do not invent a parallel implementation without checking for an established equivalent.

### 4.2 Keep changes cohesive

- One logical change per commit where practical.
- Do not mix unrelated refactoring with feature work.
- Do not change public contracts without checking all callers and documenting compatibility implications.
- Do not reformat entire legacy files for a small behavior change.
- Prefer complete, end-to-end implementation of an agreed scope over superficial placeholders.
- Do not leave dead code, unused abstractions, fake implementations, or TODO comments as substitutes for required behavior.

### 4.3 Errors, concurrency, and lifecycle

- Validate untrusted input at system boundaries.
- Return actionable errors without leaking secrets or internal sensitive data.
- Preserve diagnostic context in logs.
- Use cancellation for long-running work when supported.
- Bound concurrency and resource consumption.
- Dispose streams, processes, file handles, and other resources deterministically.
- Define timeout, retry, and recovery behavior where external processes or network calls are involved.
- Design generation and media jobs to handle interruption and partial failure explicitly.

### 4.4 Security and privacy

- Bind local-only services to loopback by default unless the owner explicitly requests network exposure.
- Do not add authentication bypasses or expose privileged backend APIs to untrusted clients.
- Apply least privilege to GitHub Actions permissions and external integrations.
- Never commit secrets, tokens, private data, generated user media, or machine-specific environment files.
- Treat prompts, uploaded files, model metadata, and external backend responses as untrusted input.
- Avoid telemetry or external network calls unless their purpose, data handling, and opt-in behavior are documented and approved.

### 4.5 Dependencies and downloads

- Prefer existing platform capabilities and dependencies already present in the repository.
- Justify new dependencies by functionality, maintenance burden, compatibility, license, and download/runtime cost.
- Do not download model weights, PyTorch, ComfyUI, or large inference environments during ordinary CI.
- Do not make a feature silently download large files. Provide explicit user control and explain expected download/storage requirements.
- Keep optional integrations optional.

## 5. Language-specific requirements

Follow the local conventions documented in [AGENTS.md](../AGENTS.md). Important points:

- **C#/.NET:** Current application target is .NET 8 / C# 12. Use focused classes, explicit dependencies, documented public contracts, and correct async/disposal behavior. Preserve established local style.
- **JavaScript:** Keep UI modules cohesive, reuse established request/DOM helpers, escape untrusted content, and avoid global state. Preserve legacy conventions in existing files; do not mass-modernize as unrelated cleanup.
- **Python:** Modify only repository-owned Python integration code unless explicitly authorized. Keep dependencies explicit and do not edit downloaded upstream repositories.
- **Shell and workflows:** Quote paths safely, validate inputs, keep permissions minimal, and avoid destructive defaults.
- **Configuration:** Validate values, document defaults, and never commit secrets.

## 6. Testing policy

Testing must match the responsibility and risk of the change.

### Unit tests

- Test deterministic domain and application logic without loading real models or requiring GPU hardware.
- Test edge cases, invalid input, failure behavior, and state transitions.
- Use fakes at external boundaries when they provide meaningful isolation.
- Avoid tests that only assert implementation details or duplicate the production algorithm.

### Integration tests

- Test contracts between application modules and infrastructure.
- Use temporary directories and disposable test data.
- Make external services and runtime prerequisites explicit.
- Keep tests deterministic and safe to run repeatedly.

### Runtime and inference tests

Real ComfyUI execution, model loading, GPU inference, and full media export are separate runtime validations. They may require large downloads and specialized hardware. Do not make them mandatory for ordinary CI.

Clearly report whether behavior was validated by unit tests, integration tests, static checks, or a real local runtime.

## 7. GitHub Actions policy

GitHub Actions is the primary automated validation environment during the current development phase.

- Reuse and improve the existing workflows rather than creating duplicate build/test pipelines.
- Use explicit workflow permissions and the least privileges needed.
- Pin actions to reviewed versions; use full commit SHAs where practical and maintain update visibility.
- Do not expose secrets to untrusted pull-request code.
- Use dependency caching only when it is safe and provides a measurable benefit.
- Avoid redundant restore/build operations where job dependencies or artifacts can be reused safely.
- Separate fast validation from optional integration tests.
- CI must not download model weights, provision paid compute, or require access to the owner's laptop.
- A green workflow must be described only as passing the checks that it actually ran.

## 8. Documentation policy

Update documentation in the same change when it affects:

- User-visible behavior.
- Configuration, defaults, or environment variables.
- Installation, startup, shutdown, or data locations.
- Module ownership or architecture.
- API contracts.
- Dependencies, licenses, or security considerations.
- Developer setup, test commands, or CI behavior.

Keep `README.md`, `AGENTS.md`, `CONTRIBUTING.md`, and the architecture documentation consistent. Distinguish current behavior from planned work. Do not add speculative commands or claim that unimplemented functionality exists.

## 9. Upstream and licensing policy

PAS is based on SwarmUI and retains inherited source code, notices, and third-party components.

- Preserve upstream copyright and license notices.
- Do not remove attribution or change inherited licenses.
- Do not modify downloaded upstream repositories or generated backend checkouts.
- Review third-party license terms before adding, bundling, or redistributing dependencies, models, extensions, or generated assets.
- Do not make legal claims about model weights or third-party components based solely on the PAS repository license.

## 10. Review and completion requirements

Every non-trivial change must be reviewed against:

- Correctness and acceptance criteria.
- Module ownership and dependency direction.
- Cohesion and file/class responsibility.
- Abstraction necessity.
- Security, privacy, and resource lifecycle.
- Test coverage and test quality.
- Documentation accuracy.
- Upstream compatibility and license notices.
- Diff scope and accidental generated/runtime files.

A completion report must state:

1. What changed and why.
2. Every file or major module changed.
3. Tests, builds, linters, or workflow runs performed.
4. Exact validation results, including failures.
5. What was not tested and why.
6. Known limitations and decisions requiring owner input.

Never claim success for an unobserved build, test, deployment, or runtime behavior.

## 11. Definition of done

A task is complete only when its agreed acceptance criteria are met, the implementation respects the module boundaries, relevant tests and documentation are updated, the available checks have been run or clearly marked as pending, and the final diff contains no unrelated changes or prohibited files.
