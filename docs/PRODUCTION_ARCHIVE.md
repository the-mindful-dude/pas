# Portable production archives

PAS supports project-level production export and import through the .pasprod archive format. A production archive is a ZIP container with a versioned JSON manifest and the media binaries owned by that production.

## Included data

The archive preserves the complete project aggregate:

- Project identity, name, description, lifecycle state and timestamps.
- Ordered scenes, scene descriptions and lifecycle snapshots.
- Ordered shots, creative briefs, prompts, negative prompts, durations, lifecycle states and asset links.
- Project asset metadata, original sanitized filenames, detected media types, SHA-256 digests, origins and generation-job provenance.
- Generation jobs, engine keys, prompts, settings, dispatch references, progress, lifecycle timestamps, failures and output asset associations.
- Every project-owned media binary referenced by the asset manifest.

Typed project, scene, shot, asset and generation-job IDs are preserved. Media storage keys are rewritten on import because they are local to the destination installation. The imported project starts at repository version 1; its internal production identities and timestamps remain intact.

## API

| Method | Route | Behavior |
|---|---|---|
| GET | /api/production/projects/{projectId}/export | Streams a .pasprod archive for one project |
| POST | /api/production/projects/import | Imports a raw .pasprod/ZIP request body and returns the created project summary |

The import request uses Content-Type: application/vnd.pas.production+zip (or application/zip). The browser workspace exposes Export production on the selected project and Import production on the project list. A successful import automatically opens the restored project.

## Integrity and safety

- Format version 1 is explicit; unknown versions are rejected rather than guessed.
- The manifest is limited to 16 MiB and 10,000 assets. The HTTP archive body and total uncompressed media are limited to 2 GiB; each media file retains the 256 MiB storage limit.
- Archive paths must be relative, unique and exactly match the manifest. Traversal paths, duplicate ZIP entries, undeclared entries and missing media are rejected.
- Every imported media file is streamed through IProductionMediaStorage, which re-detects its signature and computes SHA-256. The result must match the manifest's digest, length and declared media type when those legacy metadata fields are present. Older assets without a stored digest or MIME type are accepted only after signature validation; the destination fills in the detected type and computed digest.
- Aggregate rehydration reuses the persistence mapper and its ownership, ordering, identity and lifecycle invariants.
- An import never overwrites a project. If the stable project ID already exists, the operation returns project.duplicate before storing media.
- Media is stored before the aggregate is inserted. If validation or aggregate insertion fails, newly written media is deleted as compensating cleanup. The project becomes visible only after all media and aggregate validation succeeds.
- Export is read-only and does not alter project version or lifecycle state.

## Scope and exclusions

A .pasprod archive includes only the selected project's owned metadata and registered media. It does not include application-wide settings, login accounts, backend connection secrets, ComfyUI installations, custom nodes, model weights, or files that were never registered in the project's asset library. Those resources are machine- or installation-specific and should be provisioned separately.

Import preserves the project's stable IDs. Importing the same archive into an installation that already contains that project is intentionally rejected. A future explicit Import as copy operation may remap every project/scene/shot/asset/job ID and all references; the current import does not silently clone or overwrite.

A portable archive complements, but does not replace, a full stopped-application backup of the Production data directory. It is the supported way to move one production between PAS installations.

## Ownership hierarchy

The current implemented ownership boundary is Production Project → Scene → Shot, with assets and generation history owned by the project. In PAS product language, a project is the production workspace.

For future team collaboration, the recommended extension is Organization → Production → Scene → Shot. Organization should own membership, roles, shared settings and access policy; a production should belong to exactly one organization. The current local-first release does not create organization records or claim multi-user authorization. Add that layer together with authentication and authorization rather than introducing an empty organization wrapper now.
