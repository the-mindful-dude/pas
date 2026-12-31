# Inherited Identifier Audit and Migration Manifest

**Audited branch:** `dev`  
**Audited commit:** `e16c1ae850235c07fe969a774991ec6c1a252536`  
**Method:** Enumerated the complete Git tree, then inspected all 373 tracked text/configuration files below 250 KB by blob SHA. Binary assets were inventoried by path and retained as binary assets. Matches were classified by role and reference behavior rather than globally replaced.

## 1. Repository-owned identifiers migrated on `dev`

| Existing identifier | Target | Reason / required follow-through |
|---|---|---|
| `SwarmUI.sln` | `Studio.sln` | Repository solution filename; update workflows, docs, scripts and project references. |
| `src/SwarmUI.csproj` | `src/Studio.Server.csproj` | Repository project filename; keep its output assembly name `SwarmUI` to preserve runtime and extension compatibility. |
| `SwarmUITests/` | `Tests/` | Repository-owned test directory. |
| `SwarmUITests/SwarmUITests.csproj` | `Tests/Tests.csproj` | Test project filename; update solution and project reference. |
| `SwarmUITests` namespace | `Studio.Tests` | Test-only namespace; not used as an extension contract. |
| `SwarmUITest` base class | `TestBase` | Neutral test fixture name. |
| `Desktop` assembly metadata `SwarmUIDesktopView` | `Studio.Desktop` | Repository-owned optional desktop-shell assembly identity; update title/product/description and window title together. |
| `.github/images/swarmui.jpg` | `.github/images/studio-preview.jpg` | Renamed; Markdown references updated. |

The Grid Generator asset filename `swarmui_gridgen_local.js` is a separate extension-owned asset and remains unchanged until its runtime and extension references are confirmed. Do not infer that every path containing the upstream name is safe to rename.

## 2. Compatibility identifiers that must remain unchanged

| Identifier / behavior | Evidence and reason |
|---|---|
| Main assembly `SwarmUI.dll` and executable `SwarmUI` | Launch scripts, output-directory checks and `SwarmUI.extension.props` reference these names. Renaming them would break startup and external extension builds. |
| C# namespaces beginning `SwarmUI.*` | Used across core, built-in extensions, Razor imports and extension APIs. `ExtensionsManager` also classifies core extensions using the `SwarmUI.` namespace prefix. |
| `SwarmUI.extension.props` | External extension projects import this path. It is an extension build contract. |
| `SwarmUI.deps.props` | Imported by both the main project and the public extension property sheet. Preserve its path. |
| ComfyUI node categories `SwarmUI/*`, custom node names and metadata conventions | Serialized into ComfyUI workflows and exposed through the backend integration. Treat as protocol/UI compatibility identifiers. |
| Network User-Agent `SwarmUI/{version}` | Existing network identity; do not change as part of repository file renames. |
| Existing HTTP/WebSocket API routes, parameter IDs, metadata keys, output formats and extension hooks | External integrations and saved workflows may depend on these. |
| Docker container paths and volume names under `/SwarmUI` | Existing deployment and persistent-volume layout; changing these requires a separate migration/compatibility plan. |
| Upstream license, attribution, links, historical release references and inherited user documentation | These describe the upstream foundation and must not be rewritten as if they were PAS-originated features. |

## 3. Inherited documentation and UI text

The audit found many mentions in upstream user guides, feature documentation, model-support notes, translations, release announcements, and extension examples. Those are not automatically repository-owned identifiers. Keep them where they accurately describe inherited SwarmUI behavior, especially when the text points to upstream documentation, support channels, APIs, or release history.

The main application still has inherited product labels in installer/login pages, shared layout, server UI, welcome messages and translation strings. These are presentation/branding work, not mechanical path renames. Update them in the shared theme/layout phase, with a deliberate product vocabulary and translation strategy.

## 4. Required migration verification

The Phase 02 implementation completed the following path and test-structure changes:

1. Renamed `SwarmUI.sln` to `Studio.sln`, `src/SwarmUI.csproj` to `src/Studio.Server.csproj`, and `SwarmUITests/` to `Tests/`.
2. Updated solution, project, workflow, script and documentation references to the new paths.
3. Preserved the server output assembly/executable name `SwarmUI` and all extension-facing contracts listed in section 2.
4. Kept the test project isolated under `Tests/` with the `Studio.Tests` namespace and `TestBase` fixture base class.
5. Added `scripts/audit_repository_names.py`. It scans Git index paths and exact indexed blob contents (including staged changes), using a single batched `git cat-file` stream rather than the mutable worktree. Blob contents are decoded and scanned incrementally in bounded chunks, so large tracked media files do not require loading the entire repository or an entire blob into memory. This makes the audit deterministic for the commit being validated, detects staged stale references, and avoids following symlinks or silently skipping a tracked file missing from the worktree. It decodes UTF-8, BOM-marked UTF-16 and BOM-marked UTF-32 text, rejects retired path references, ignores binary assets, and permits historical source-name mentions only in this manifest. Malformed text carrying a recognized Unicode BOM fails closed instead of silently abandoning the remainder of the blob, preventing invalid byte sequences from concealing a later retired identifier. Git paths are decoded with filesystem-compatible surrogate escaping so unusual names containing tabs, newlines or non-UTF-8 bytes do not break index parsing. Its `scripts/tests/` regression suite covers clean trees, stale paths/content, the historical-manifest exemption, binary assets, UTF-16/UTF-32 endianness, UTF-8 BOM handling, symlink targets, staged-index changes, missing worktree files, unmerged index entries and large streamed blobs. The script is wired into the build workflow and Linux test launcher.
6. GitHub Actions build, formatting and NUnit validation remain pending.
7. Final tracked-tree verification and CI validation remain pending.

## 5. CI validation contract and SDK requirements

The primary build workflow deliberately installs both .NET SDK 8 and SDK 10:

- `src/Studio.Server.csproj` targets `net8.0`, so SDK 8 remains the explicit target-framework toolchain.
- Application startup calls `Utilities.CheckDotNet("10")`, which inspects the installed SDK list and reports SDK 10 as a prerequisite. The application smoke-test jobs therefore need SDK 10 installed as well.
- The project's `RollForward=Major` setting does not replace the explicit SDK installation check; keep both SDKs available in CI rather than assuming runtime roll-forward satisfies it.

The lightweight migration checks run before the .NET build: the isolated Python regression suite and the tracked-repository naming audit. The primary job then builds `Studio.sln`, runs `Tests/Tests.csproj` with NUnit, and verifies formatting. Separate application smoke-test jobs exercise normal startup and extension startup. These jobs must not download model weights or require GPU inference.

The workflow currently declares `workflow_dispatch` on `dev`, but GitHub only offers manual dispatch when that trigger is also present on the default branch. The current default-branch workflow does not declare it. Do not modify `main` to work around this; validation must use a supported branch/PR workflow path or a maintainer-approved default-branch update.
