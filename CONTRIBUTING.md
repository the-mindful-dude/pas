# Contributing to Personal AI Studio

Thank you for helping improve PAS. PAS is independently maintained on top of the SwarmUI codebase. Contributions must preserve the reliability of the inherited application while moving the project toward a modular, local-first AI media production studio.

Before contributing, read:

- [Agent instructions](AGENTS.md)
- [Development policy](docs/DEVELOPMENT_POLICY.md)
- [Architecture guide](docs/ARCHITECTURE.md)

## 1. Scope and coordination

- Work should address a clearly defined issue, defect, or agreed project objective.
- Discuss substantial product, security, licensing, data-model, or architecture changes with the project owner before implementation.
- Keep each change focused on one responsibility. Split unrelated work.
- Do not silently expand scope or perform broad refactors as part of a feature.
- Do not claim a capability is implemented when it is only planned or partially wired.

## 2. Branch and repository workflow

PAS has one long-lived development branch:

- **Target branch: `dev`**
- Do not create `dev/*`, `feature/*`, `fix/*`, or other agent branches in the PAS repository.
- Repository-maintained changes are committed to `dev`.
- Never push automated or agent-authored changes to `main`.
- The project owner alone decides when changes are ready to promote from `dev` to `main`.

External contributors may work in their own fork and submit a pull request targeting PAS's `dev` branch. Do not submit a contribution directly to `main`.

Review the diff before submitting. A pull request should explain the problem, approach, relevant module boundaries, tests performed, and any known limitations.

## 3. Engineering standards

The requirements in [docs/DEVELOPMENT_POLICY.md](docs/DEVELOPMENT_POLICY.md) are mandatory.

In particular:

- Isolate logic by responsibility. Avoid god classes, god components, oversized files, and unrelated functions grouped together.
- Define explicit module boundaries and keep dependency direction clear.
- Use interfaces and abstractions at meaningful boundaries; avoid speculative abstraction and unnecessary layers.
- Keep UI code focused on presentation and interaction. Put application rules in application/domain components.
- Keep backend-specific implementation details behind adapters or extension boundaries.
- Avoid circular dependencies, hidden global state, duplicated business rules, and service-locator patterns.
- Handle failures explicitly and preserve useful diagnostic context.
- Consider cancellation, concurrency, cleanup, and partial failure for long-running work.
- Do not add a dependency unless its value, maintenance cost, and licensing are understood.
- Preserve upstream notices and third-party license obligations.

Match the conventions of the code being changed. Do not reformat or modernize unrelated legacy files.

## 4. AI-assisted development

AI-assisted and agentic coding tools are permitted in PAS. They do not remove the need for engineering review.

- Automated tools must follow [AGENTS.md](AGENTS.md) and this policy.
- The project owner is responsible for reviewing and accepting repository-maintained changes.
- Every change must be understandable, traceable, and validated to the extent practical.
- Do not accept generated code solely because it compiles or because an AI tool claims it is correct.
- Review security-sensitive code, external input handling, concurrency, filesystem operations, and dependency changes especially carefully.
- Agents must state which checks actually ran and must not invent test results.

## 5. Testing and validation

Choose validation appropriate to the change:

- C#: build the affected project/solution and run relevant NUnit tests.
- Browser JavaScript/CSS: run available lint, syntax, and targeted UI checks; test supported browsers when runtime access is available.
- Python integration code: run syntax/static checks and focused tests without modifying downloaded upstream code.
- Shell scripts: run shell syntax checks and relevant static analysis.
- GitHub Actions and configuration: validate YAML and workflow behavior; keep permissions minimal.
- Documentation: check links, commands, paths, branch names, and consistency with the actual repository.

Existing CI workflows cover the .NET solution, application CI modes, and NUnit tests. Extend those workflows when needed rather than duplicating equivalent jobs.

Normal CI must not download model weights, provision a GPU, or install multi-gigabyte inference environments. Tests requiring ComfyUI, model files, a GPU, or external services must be explicitly classified and opt-in.

When local runtime testing is unavailable, state that clearly. Static inspection is not equivalent to an integration test.

## 6. Repository safety

Never commit:

- Model weights, generated media, user outputs, runtime databases, caches, or personal data.
- Secrets, API keys, access tokens, private URLs, or machine-specific environment files.
- Generated build output or downloaded upstream repositories.
- Changes to `Data/`, `Models/`, `Output/`, `dlbackend/`, `src/bin/`, or `src/obj/` unless an explicitly approved task requires a narrowly scoped change to tracked code (runtime data and downloaded upstream contents remain off-limits).

Do not modify externally installed extensions unless the task explicitly targets a specific extension.

## 7. Pull request checklist

Before requesting review, confirm:

- [ ] The change solves one clearly described problem.
- [ ] The owning module and its boundaries are clear.
- [ ] Responsibilities are isolated; no unnecessary coupling or speculative abstraction was introduced.
- [ ] Existing behavior and upstream functionality are preserved unless the change intentionally alters them.
- [ ] Tests or static checks were added or updated where appropriate.
- [ ] Documentation and configuration examples reflect the actual behavior.
- [ ] No generated files, runtime data, secrets, or unrelated formatting changes are included.
- [ ] The description lists checks that ran, checks that were skipped, and known limitations.
- [ ] The pull request targets `dev`.

## 8. Licensing

PAS retains the upstream SwarmUI code and its applicable license notices. Keep existing copyright and attribution notices intact. New contributions are distributed under the repository's applicable licensing terms; review [LICENSE.txt](LICENSE.txt) and any relevant third-party notices before contributing. Do not add a separate contributor license assignment or change project licensing without explicit approval from the project owner.
