# Production persistence

## Decision

PAS already pins LiteDB 5.0.21 in `src/SwarmUI.deps.props`. The production module reuses that dependency rather than adding a second database provider, ORM or native database runtime. LiteDB is embedded and local-first, so the first project workspace does not require a separate database server or service.

## Location and contents

The host passes its existing application data directory to `AddProductionPersistence`. The repository creates:

```text
<DataDirectory>/
  Production/
    production.db
    Media/
      media/
        {generated-guid}.{detected-extension}
```

The database stores one aggregate document per project, including ordered scenes and shots, project-owned asset metadata, shot/asset links, generation history and nullable pre-archive lifecycle snapshots. The snapshots distinguish records archived by a project operation from records already archived independently. Generation settings are stored as explicit key/value entries so parameter names remain opaque and are not constrained by BSON field-name syntax. It stores opaque asset storage keys, not filesystem paths. Media binaries are stored separately beneath `Production/Media` by the validated file adapter; the database and media directory must be backed up together.

## Transactions and concurrency

Project creation inserts a new aggregate document in a transaction. Versioned reads return the aggregate and exact stored version in one read. Updates replace the complete aggregate in a transaction after checking the stored version against `expectedVersion`. New projects begin at version 1; each successful update increments the version. A stale writer receives `ProductionConcurrencyException` and cannot overwrite a newer aggregate. Repository operations are serialized within an instance; LiteDB owns file-level access and transaction handling.

## Schema upgrades

The `_schema` collection stores the current integer schema version. Version 1 was the initial aggregate schema. Version 2 adds nullable project, scene and shot pre-archive lifecycle snapshots; LiteDB's additive document fields default to null for existing records. Version 3 adds nullable source-generation-job provenance to assets, preserving compatibility with imported and pre-existing assets that have no source job. Bootstrap is idempotent and updates the schema marker without rewriting or guessing legacy lifecycle state. Future migrations must be added as sequential, deterministic steps and must preserve user data. If a database reports a schema newer than the running application supports, startup fails with `persistence.schema_newer`; the adapter never silently downgrades a database.

## Error behavior

- `persistence.open_failed`: database could not be opened or migrated.
- `persistence.storage_unavailable`: application data directory is unavailable.
- `persistence.read_failed`: project read/list failed.
- `persistence.corrupt`: stored identifiers, timestamps or aggregate relationships failed domain rehydration validation.
- `persistence.write_failed`: LiteDB write failed.
- `persistence.update_failed`: update did not affect a stored aggregate.
- `persistence.schema_newer`: database was created by a newer application.
- `project.duplicate`: project ID already exists.
- `project.not_found`: a save targets a missing project.
- `ProductionConcurrencyException`: stored version differs from the caller's expected version.

The media adapter accepts PNG, JPEG, GIF, WebP, MP4, WebM, WAV and MP3 signatures up to 256 MiB per file. Uploads are streamed to temporary files, hashed, validated and atomically renamed; media storage keys cannot select arbitrary paths. The no-persistence host uses an in-memory media adapter. If a project metadata commit fails after media storage, the application service removes the newly written file; rollback failures are surfaced explicitly.

The adapter does not catch and conceal cancellation, domain validation or concurrency exceptions.

## Backup and restore

Stop PAS cleanly before copying the complete `Production` directory. Restore it while PAS is stopped, preserving the directory contents. This ensures the database and any future project media directories can be backed up and restored together. Do not copy an actively written database as a substitute for a consistent backup.

The repository does not delete archived projects or referenced assets. Durable startup performs a conservative media reconciliation pass: it inventories only files matching PAS-managed media keys, builds the referenced-key set from every project (including archived projects), and deletes only unreferenced files older than seven days. Recent orphans are retained to protect interrupted uploads and generation-output commits. This is storage recovery, not user-facing asset deletion; it never removes a project-owned asset.

## Media write failures and disk-full recovery

Media ingestion maps storage write failures to stable application codes. Recognized disk-full native error values (POSIX `ENOSPC` 28 and Windows `ERROR_HANDLE_DISK_FULL` 39 / `ERROR_DISK_FULL` 112) become `media.storage.disk_full`; other storage I/O failures become `media.storage.write_failed`. Failures while reading the caller-supplied upload stream are kept separate as `media.stream.read_failed`, so a broken client stream is not misdiagnosed as a full PAS volume.

The project media upload and .pasprod import endpoints return HTTP 507 Insufficient Storage for `media.storage.disk_full`, with instructions to free space on the PAS data volume and retry. The write path still uses same-volume temporary files and atomic finalization. On failure it attempts best-effort temporary-file cleanup without masking the original storage error. It deliberately does not rely on a free-space preflight: available-space checks race with other writers and cannot guarantee a subsequent write will succeed.

## Portable production archives

The Production workspace provides a versioned .pasprod ZIP archive for moving one complete project between PAS installations. Its manifest preserves the full project aggregate and maps each owned asset to a media entry. Import revalidates archive paths, format signatures, lengths and SHA-256 digests before adding the project. Media storage keys are regenerated for the destination; project, scene, shot, asset and generation-job IDs remain stable. Existing project IDs are rejected rather than overwritten. If import fails before the aggregate is committed, newly stored media is removed as compensating cleanup.

The archive is not a replacement for a full application data backup: it excludes global settings, accounts, backend secrets, ComfyUI installations, custom nodes and model weights. See [PRODUCTION_ARCHIVE.md](PRODUCTION_ARCHIVE.md) for the exact contract and limits.

## Host registration

The existing ASP.NET host supplies its established `Program.DataDir` during `WebServer.Prep` and registers the services unless the inherited `NoPersist` mode is enabled:

```csharp
services.AddProductionPersistence(existingDataDirectory);
```

This registers the repository, file media storage and project, workspace, asset, generation and generation-output application services. It also registers startup recovery services. Before the host begins accepting requests, generation recovery reconciles queued/running jobs left by an earlier process: a running job with one or more durable source-job-linked output assets is completed from those assets; a queued job or a running job without durable outputs is marked failed with `generation.interrupted`. Recovery uses optimistic concurrency retries, is idempotent, and logs failures without preventing the rest of PAS from starting. Jobs that cannot be reconciled remain available for retry on the next startup. A separate durable media recovery service then inventories managed files and removes only unreferenced objects older than the seven-day grace period. It also removes only strictly named, inactive upload temporary files older than the same grace period; recent files, active/locked uploads, malformed names and unrelated files are retained. Cleanup reports reclaimed bytes and per-file failures. Both recovery services log failures without preventing the rest of PAS from starting; a later startup retries maintenance. `NoPersist` deliberately skips durable recovery and uses process-local project/media adapters. It does not start ComfyUI, load models, or perform inference. User-facing API/page routes are completed with the project workspace phase.

## Validation

`Tests/ProductionPersistenceTests.cs` contains temporary-storage integration tests for aggregate restart/re-hydration, stable typed IDs, generation history and output references, optimistic concurrency, multi-project isolation, duplicate IDs, schema bootstrap, newer-schema rejection, cancellation startup recovery of interrupted generation jobs, and conservative media orphan cleanup. The media recovery test verifies that referenced files survive even when old, aged orphans are removed, and recent unreferenced files remain inside the grace period. The generation recovery test verifies durable output completion, failure of queued/running jobs without outputs, shot association and idempotent repeated recovery. These tests are authored but have not yet been executed in a working checkout or CI run.
