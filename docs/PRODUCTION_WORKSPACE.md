# Production project workspace API

The project workspace API is a separate application surface from the retained image/video generation page. It exposes project lifecycle and metadata without coupling the domain to ASP.NET or a generation backend.

## Browser workspace

The `/Production` Razor page is a unified project production workspace. Its hierarchy is Project → Scene → Shot: the project list/create screen is a separate entry view; selecting a project opens a full-width workspace with a persistent project header and metrics, a scene rail controlling the ordered sequence, a selected-scene workspace containing ordered shots, and a contextual shot editor capturing creative brief, positive/negative prompts and optional duration. An explicit “All projects” action returns to project selection. Project, scene and shot operations stay in the same workspace rather than navigating to disconnected CRUD pages. Legacy archived projects without lifecycle snapshots remain read-only. The page retains the host installation and login guards and links back to the generation page. Its client is isolated in `src/wwwroot/js/production/workspace.js`; layout and responsive styles live in `src/wwwroot/css/production-workspace.css`. The client uses DOM text nodes rather than HTML string injection, surfaces validation and concurrency errors, refreshes the selected aggregate after a stale write, and sends the selected project version with every mutation. Scene and shot cards expose ordering controls with contextual disabled states; archive actions explain retention. The hierarchy uses layered neutral surfaces, subtle hover elevation, active selection, rounded controls, focus-visible outlines, responsive stacking and reduced-motion behavior. Archived projects are read-only in the UI.

## Routes

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/production/projects` | List projects with status, activity, scene/shot/asset/job counts and version |
| POST | `/api/production/projects` | Create a project from a required name and optional description |
| GET | `/api/production/projects/{id}` | Read project metadata, ordered scenes and newest-first asset summaries; generation history is excluded from this potentially large response |
| GET | `/api/production/projects/{projectId}/generation-jobs` | Query project-scoped generation history with scene, shot, status, text search and bounded pagination |
| GET | `/api/production/projects/{projectId}/export` | Export the complete project aggregate and its registered media as a .pasprod archive |
| POST | `/api/production/projects/import` | Import and validate a raw .pasprod/ZIP archive without overwriting an existing project |
| PUT | `/api/production/projects/{id}` | Update name and/or description in one versioned save |
| POST | `/api/production/projects/{id}/archive` | Archive a project using its current version and capture nested lifecycle snapshots |
| POST | `/api/production/projects/{id}/restore` | Restore a project using its current version and exact pre-archive lifecycle states |
| POST | `/api/production/projects/{id}/media` | Import validated media and optionally attach it to a shot |
| GET | `/api/production/projects/{id}/assets/integrity` | Inspect registered media bytes and compare signatures, SHA-256 and metadata without modifying files |
| GET | `/api/production/projects/{id}/assets/{assetId}/content` | Stream an asset only when it belongs to the supplied project |
| POST | `/api/production/projects/{id}/scenes` | Create an ordered scene |
| PUT | `/api/production/projects/{id}/scenes/{sceneId}` | Update scene name and/or narrative description |
| POST | `/api/production/projects/{id}/scenes/{sceneId}/move` | Reorder a scene within its project |
| POST | `/api/production/projects/{id}/scenes/{sceneId}/archive` | Archive a scene and its shots without deleting references |
| POST | `/api/production/projects/{id}/scenes/{sceneId}/shots` | Create an ordered shot within a scene |
| PUT | `/api/production/projects/{id}/scenes/{sceneId}/shots/{shotId}` | Update shot name, creative brief, prompts and duration |
| POST | `/api/production/projects/{id}/scenes/{sceneId}/shots/{shotId}/move` | Reorder a shot within its scene |
| POST | `/api/production/projects/{id}/scenes/{sceneId}/shots/{shotId}/archive` | Archive a shot while retaining its history and asset references |

Project IDs are stable GUIDs. Every mutation requires a positive version. Metadata and scene/shot `PUT` commands accept the JSON `version` field or the `If-Match` header; bodyless lifecycle and ordering commands require `If-Match`. All scene and shot commands include the project ID and validate nested ownership against that aggregate. Scene and shot ordering is zero-based and contiguous; archived records cannot be reordered or edited. Shot duration is optional and can be explicitly cleared. Successful responses return the incremented version. A stale write returns HTTP 409 with `project.concurrency_conflict`; malformed IDs and missing version tokens are rejected before mutation. Domain validation errors are returned as structured validation responses. A project that cannot be archived because generation is queued or running returns a conflict.

List and detail summaries include counts derived from the aggregate; no media binary is returned. The asset library supports metadata inventory, image/video/audio previews, filename/type filtering, SHA-256 duplicate grouping and guarded removal. Duplicate groups are advisory and do not automatically merge or delete files. Shot asset references are included in workspace detail summaries and shown on each asset card. Users can detach a reference from its shot without deleting the library asset; once all shot references are detached, unused imported assets can be removed. Generated outputs remain protected by immutable generation history. The delete operation checks the current project version before changing the aggregate, commits metadata removal first, then deletes the managed media object; if physical deletion fails, it reports deferred cleanup and startup orphan reconciliation can reclaim the unreferenced file. Shot detachment is itself versioned and does not delete the underlying asset. Scene summaries retain their explicit order. Project metadata updates apply name and description together in one aggregate save. Project hard deletion remains deferred. Asset deletion is supported only after explicit shot detachment and only when generation history does not retain the asset. Archive is the supported reversible lifecycle operation; project records and media references are retained.

## Persistence modes

Normal startup registers the LiteDB repository beneath the existing application data directory at `Production/production.db`. When the host is started with its existing no-persistence mode, the same application services and HTTP routes are registered against in-memory project and media adapters. They preserve project version semantics and intentionally lose project records and uploaded media when the process exits.

The API is a local application boundary, not a multi-user authorization system. Project-scoped operations always resolve the supplied project ID through the repository; no project is implicitly selected or shared between requests.


## Production hierarchy and interaction model

- **Project context:** project identity, lifecycle, progress counts and project-level actions remain at the top of the selected workspace.
- **Scene rail:** scenes are displayed in stable order, with shot counts and lifecycle labels. Selecting a scene updates the adjacent workspace without losing project context. Up/down controls persist ordering through versioned aggregate writes.
- **Scene workspace:** scene notes and lifecycle actions are contextual to the selected scene. Its shot list is the production sequence for that scene.
- **Shot editor:** selecting a shot opens its creative brief, positive prompt, negative prompt and optional duration in place. These fields are backend-neutral production intent; generation execution and settings association are handled in the later generation integration phase.
- **Retention:** scene/shot archive is non-destructive. No hard-delete route is exposed; generation history and asset references remain attached to their stable IDs.
- **Concurrency:** every mutation uses the aggregate's current version. A stale write returns 409 and the client reloads the selected project before another edit.

The generation history panel queries the project-scoped history endpoint rather than downloading every job with project details. It supports debounced text search across engine, prompts, dispatch references and failure details, lifecycle-status filtering, contextual scene/shot filters, and incremental 25-item pagination (up to 100 per API page). Scene selection constrains the shot choices to that scene; changing scenes clears a shot selection that no longer belongs to the selected scene. Requests are correlated so a late response from a previous project or filter cannot overwrite the current result. The API returns a stable newest-first page, total match count and the project version used to shape the result. Project details retain the `generationJobs` field for response compatibility but return an empty array; consumers should use the dedicated paginated endpoint.

The HTTP integration suite runs the actual route group on an ephemeral local Kestrel listener. It exercises project/scene/shot mutations, optimistic concurrency, project ownership, generation-history filters, and a durable LiteDB host restart that re-reads the originating shot and generation-job associations. The test host uses the in-memory adapter for isolated HTTP contract tests and a temporary LiteDB data directory for restart coverage; it does not start ComfyUI or download model files. These integration tests are part of the NUnit project and still require execution in a .NET 10-capable environment.

The current workspace deliberately does not pretend to be a full timeline or media editor. The project asset library and generation activity history are integrated into this same project context; the existing generator remains a separate execution surface until its concrete dispatcher adapter is connected. The selected project can be exported as a portable .pasprod archive, and an archive can be imported from the project list. Import validates the manifest, archive paths, media signatures and SHA-256 values, then restores the project and its media under the same stable IDs. See [PRODUCTION_ARCHIVE.md](PRODUCTION_ARCHIVE.md) for format, limits, exclusions and failure behavior.


## Shot-to-generation handoff

The shot editor exposes **Use in Generate** for an editable project/scene/shot. The action stores a short-lived, same-origin handoff object in session storage and opens the existing /Text2Image generator. It pre-fills the existing positive and negative prompt controls, triggers their normal input events, and adds a contextual banner with project/scene/shot identity and a return link. It does not submit a generation automatically: the user reviews model, dimensions, seed, batch and other generator settings and explicitly starts generation. The handoff payload is removed from session storage when consumed; prompts are not placed in the URL. Returning to the production workspace restores the selected project, scene and shot using stable IDs. The generator remains independent of the production domain and can still be used normally without a handoff.


## Production generation job API

Production generation jobs are project-owned records and can optionally be associated with a scene and shot. All job mutations use the parent project's optimistic version via `If-Match`; a successful response returns the job state and incremented project version. A stale write returns HTTP 409 and callers must reload the project before retrying.

- `POST /api/production/projects/{projectId}/generation-jobs` creates a queued job with an engine key, prompt, negative prompt, settings and optional scene/shot identity.
- `GET /api/production/projects/{projectId}/generation-jobs/{jobId}` reads its current durable state.
- `GET /api/production/projects/{projectId}/generation-jobs` accepts optional `sceneId`, `shotId`, `status`, `search`, `offset` and `limit` query parameters. Results are ordered newest-first with a stable ID tie-breaker; the default page is 25 and the maximum page size is 100. Search is bounded to 200 characters and covers engine, prompts, dispatch reference and failure details. The response includes total matches, offset, limit and the project version used to shape the page. Filtering, deterministic ordering and page selection live in the application-layer `ProductionGenerationHistoryService`, not in the HTTP endpoint. The service reads one versioned project aggregate before filtering, so the endpoint cannot query jobs across projects. Both durable and no-persistence hosts register the same query service.
- `POST .../{jobId}/dispatch` records the backend dispatch reference.
- `POST .../{jobId}/start`, `progress`, `complete`, `fail` and `cancel` advance the job lifecycle.
- `POST /api/production/projects/{projectId}/assets` registers generated output metadata using an opaque storage key. The request must identify the running source job. The API stores that job ID on the asset metadata. Backend adapters should use `ProductionGenerationOutputService.ImportOutputAsync` to stream produced bytes into managed storage and register the output in one application operation; the adapter supplies a stable output identity from the backend task/output index.

Completion requires at least one output asset already registered to the same project. Each newly registered generated asset retains its source generation job ID (persistence schema v3). For a shot-associated job, completion verifies any recorded source-job identity and automatically attaches every output asset to the originating shot with `Output` usage. This happens within the same aggregate save as the completed job, so the job's output IDs and shot asset references cannot diverge through a partial application-level update. Cross-project output IDs, duplicate output links and invalid job transitions are rejected. The generation API is an orchestration boundary; it does not dispatch ComfyUI work itself or bypass the existing generation engine. A backend adapter/dispatcher still needs to invoke these lifecycle operations and register its produced media.


Backend output ingestion uses a deterministic storage ID derived from project ID, generation job ID and the adapter-supplied output identity. Repeated callbacks with the same identity and bytes reuse the same media file and asset record; a retry with different bytes or detected media format is rejected. If the file is committed but the aggregate metadata write fails, newly created files are removed; pre-existing files are retained for retry recovery.

Output registration is retry-safe: the source job ID plus opaque storage key identifies one output. A repeated callback with matching metadata returns the existing asset ID, including after the job has completed, without writing another aggregate version. Reusing that identity with different media metadata returns `generation.output.idempotency_conflict`. Completion callbacks are also idempotent when the already-succeeded job has the same output set; duplicate IDs in a callback are normalized before comparison. This prevents timeout/retry delivery from creating duplicate asset records or shot links.

The deterministic application tests cover queue, dispatch reference, start, monotonic progress, output registration, repeated output callbacks, conflicting retries, duplicate completion, optimistic versions and shot output attachment without starting inference or downloading model weights.

Live callback ingestion uses a bounded two-item work queue. Final-output callbacks apply backpressure while media storage catches up, preventing unbounded image-byte accumulation and silent output loss. Queue closure is synchronized with output submission; late callbacks are rejected. Progress updates are coalesced and best-effort. If a backend reports completion without any registered production output, the job is failed with `generation.output.none` and an application error is propagated rather than returning a false success.


## Project media import and retrieval

The project detail response includes a newest-first `assets` collection with stable asset ID, detected media kind, origin, sanitized filename, MIME type, digest, source generation job, creation time and a project-scoped content URL. Storage keys are intentionally omitted from this browser-facing summary. The `/Production` workspace renders this collection as a responsive asset library with filename/type/origin filtering, lazy image previews, native video/audio playback, and open/download actions. The upload control is disabled for archived projects. When a scene and shot are selected, a new import is automatically attached to that shot as a `Reference`; otherwise it remains project-level.

The workspace exposes project-scoped media upload and content routes:

- `POST /api/production/projects/{projectId}/media` accepts multipart form data with a required `file`, the current project version in `If-Match`, and optional paired `sceneId` and `shotId` fields plus `usage`. A shot association requires both IDs; supply neither for a project-level asset. Imported assets default to `Reference` usage.
- `GET /api/production/projects/{projectId}/assets/{assetId}/content` streams the stored bytes only after resolving the asset through the supplied project aggregate. Range requests are supported for video playback and seeking.
- The response records the stable asset ID, detected media kind/type, sanitized filename, SHA-256 digest, opaque storage key and new aggregate version. Client-supplied MIME types and extensions are not trusted.

The local file adapter stores media beneath `Program.DataDir/Production/Media`. It currently accepts PNG, JPEG, GIF, WebP, MP4, WebM, WAV and MP3 by inspecting their file signatures, with a 256 MiB per-file limit (the host's configured Kestrel receive limit can impose a lower effective request limit). Each upload is streamed to a same-directory temporary file while hashing; it is renamed to a random collision-resistant key only after validation and flush. User filenames never become path components. Storage keys are restricted to the generated `media/{guid}.{extension}` format, and content access resolves metadata within the requested project before opening a file.

The application service writes media bytes before the aggregate metadata. If the expected-version save or shot association fails, it compensates by deleting the newly written file, preventing normal failed imports from leaving orphaned media. In `NoPersist` mode the host uses a process-local media store alongside its in-memory project repository. The media adapter contract remains separate from the domain and can later support additional storage backends without changing project or shot contracts.

### Media integrity verification

The asset library exposes a read-only project-scoped integrity report at `GET /api/production/projects/{projectId}/assets/integrity`. The inspection streams each registered file, recomputes SHA-256, detects its actual container signature and compares the detected media type and digest with project metadata. It classifies healthy, missing, unreadable, invalid-format, hash-mismatch and metadata-mismatch assets. Reports contain asset IDs and diagnostic metadata only; opaque storage keys and filesystem paths are not returned.

Media upload and project archive import return HTTP 507 with the stable `media.storage.disk_full` code when the PAS data volume is full; the response instructs the operator to free space and retry. Source-stream read failures are reported separately from storage write failures.

The **Verify media** workspace action checks every registered asset and shows per-asset findings. It reads and hashes the complete media bytes, so runtime depends on library size and storage speed. Verification is non-destructive: it never overwrites, deletes or automatically repairs a file. Missing media should be restored from a known-good data-directory backup or re-imported. Hash or format mismatches should be replaced only from a trusted original or verified `.pasprod` archive. Unreadable files require checking storage availability and filesystem permissions. Signature verification is not a full codec/decode or malware scan.

This initial ingestion path deliberately does not perform transcoding, thumbnail generation, codec-level decoding or content scanning. Signature checks establish the supported container family, not that every uploaded file is fully decodable. Missing files are surfaced as not found; no hard-delete or automatic deduplication endpoint is exposed.


## Automatic generator integration

The shot handoff carries stable project, scene and shot IDs in generator extra metadata. The server validates these identifiers against the project aggregate and creates a durable job after backend selection. It records the backend handler key, selected model and core generation parameters, plus a request-scoped dispatch correlation reference. The live generator callback feeds throttled progress into the job and queues accepted final media outputs for managed storage. Output ingestion uses a stable request/batch/output identity, records source-job provenance and attaches assets to the originating shot. Completion, backend failure and cancellation advance the durable job independently of browser state. Requests without production metadata retain the existing generator path. The coordinator serializes callbacks and retries optimistic-concurrency conflicts. Pre-backend tool-only paths that return media before backend selection remain outside this integration.


### Tool-only object-builder generations

Object-builder requests that return a final image without selecting a normal generation backend now create a production job under the stable engine key `pas.object-builder`. The final image is ingested and linked to the selected shot through the same managed output coordinator. Requests that continue into a normal backend still create one job for the final backend execution; intermediate builder images are not registered as shot outputs.
