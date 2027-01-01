# Production project workspace API

The project workspace API is a separate application surface from the retained image/video generation page. It exposes project lifecycle and metadata without coupling the domain to ASP.NET or a generation backend.

## Browser workspace

The `/Production` Razor page is a separate project-management surface. It provides project creation, filtering, selection, detail summaries, metadata editing, archive confirmation and safe restoration when a recoverable lifecycle snapshot exists. Legacy archived records without a snapshot remain read-only. The page retains the host installation and login guards and links back to the generation page. Its client is isolated in `src/wwwroot/js/production/workspace.js`; layout and responsive styles live in `src/wwwroot/css/production-workspace.css`. The client uses DOM text nodes rather than HTML string injection, surfaces validation and concurrency errors, refreshes the selected aggregate after a stale write, and sends the selected project version with every mutation. Archived projects are read-only in the UI.

## Routes

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/production/projects` | List projects with status, activity, scene/shot/asset/job counts and version |
| POST | `/api/production/projects` | Create a project from a required name and optional description |
| GET | `/api/production/projects/{id}` | Read project metadata and ordered scene summaries |
| PUT | `/api/production/projects/{id}` | Update name and/or description in one versioned save |
| POST | `/api/production/projects/{id}/archive` | Archive a project using its current version and capture nested lifecycle snapshots |
| POST | `/api/production/projects/{id}/restore` | Restore a project using its current version and exact pre-archive lifecycle states |

Project IDs are stable GUIDs. Every mutation requires a positive version. The metadata `PUT` accepts the JSON `version` field or the `If-Match` header; the bodyless archive command requires `If-Match`. Successful responses return the incremented version. A stale write returns HTTP 409 with `project.concurrency_conflict`; malformed IDs and missing version tokens are rejected before mutation. Domain validation errors are returned as structured validation responses. A project that cannot be archived because generation is queued or running returns a conflict.

List and detail summaries include counts derived from the aggregate; no media binary is returned. Scene summaries retain their explicit order. Project metadata updates apply name and description together in one aggregate save. No hard-delete route or delete button is exposed: project deletion is intentionally deferred until asset/history reference checks, media retention policy and explicit destructive confirmation are implemented. Archive is the supported reversible lifecycle operation; project records and media references are retained.

## Persistence modes

Normal startup registers the LiteDB repository beneath the existing application data directory at `Production/production.db`. When the host is started with its existing no-persistence mode, the same application services and HTTP routes are registered against an in-memory repository. The in-memory adapter copies aggregates at every read/write boundary, preserves the same version semantics, and intentionally loses its contents when the process exits.

The API is a local application boundary, not a multi-user authorization system. Project-scoped operations always resolve the supplied project ID through the repository; no project is implicitly selected or shared between requests.
