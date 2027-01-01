# Production domain contracts

This document defines the first implemented production domain baseline. It is intentionally storage- and engine-neutral. Persistence adapters, HTTP endpoints, UI workflows and concrete generation dispatch are later phases.

## Module boundaries

- `Studio.Production.Domain`: typed identities, aggregate entities, lifecycle rules, ownership, ordering and validation.
- `Studio.Production.Application`: project use cases and ports for aggregate persistence and generation dispatch.
- Future persistence adapters implement `IProductionProjectRepository`; they do not leak database records or ORM types into the domain.
- Future generation adapters implement `IProductionGenerationDispatcher`; they translate a backend-neutral dispatch request into a particular engine protocol.

```text
Presentation / API
       |
       v
Application services
   |             |
   v             v
Project repo   Generation dispatcher
   |             |
   v             v
Storage adapter Backend adapters
   |
   v
ProductionProject aggregate
   |-- Scenes
   |    |-- ordered Shots
   |    |      |-- reusable Asset links
   |    |
   |-- project-owned Assets
   |
   |-- Generation Jobs
          |-- optional Scene/Shot association
          |-- prompt and settings snapshot
          |-- output Asset IDs
```

## Identity and aggregate ownership

All entity identifiers are strongly typed wrappers around GUIDs: `ProjectId`, `SceneId`, `ShotId`, `AssetId` and `GenerationJobId`. IDs are generated independently and are not derived from names or ordering positions.

`ProductionProject` is the aggregate root. A project owns its scenes, asset catalog and generation history. A scene belongs to exactly one project and owns its shots. A shot belongs to exactly one scene and project. A generation job belongs to one project and may optionally target a scene and shot; a shot association always requires its scene association.

Assets are project-owned records. Shots reference them through `ShotAssetLink` values that record usage and order. The same project asset can be linked to multiple shots; cross-project attachment is rejected. The storage key is an opaque string, not a filesystem path. A storage adapter alone interprets it.

Collections exposed by the aggregate are read-only views. Child mutation methods are internal; callers mutate through `ProductionProject`, which checks ownership and archive rules and updates the aggregate timestamp.

## Ordering

Scene order and shot order are zero-based, contiguous positions. Move operations require an index within the current collection and normalize all affected positions after moving. Asset links have their own per-shot order and are normalized after removal or movement. Stable IDs remain unchanged when order changes.

## Lifecycle rules

| Entity | States | Key constraints |
|---|---|---|
| Project | Draft, Active, Archived | Archived projects cannot be edited. A project cannot be archived while a generation job is queued or running. Archiving cascades to scenes and shots. |
| Scene | Planned, InProgress, Complete, Archived | Archived scenes cannot be edited or targeted by new jobs. Completion requires at least one shot; every non-archived shot must be Generated or Approved. |
| Shot | Planned, Ready, Generating, Generated, Approved, Rejected, Archived | Only valid transitions are accepted; archived shots cannot be edited or targeted by new jobs. |
| Generation job | Queued, Running, Succeeded, Failed, Cancelled | Progress is monotonic from 0 to 99 while running; success sets 100 and requires one or more project-owned output assets. Failure requires a stable error code. Cancellation is allowed only before a terminal state. |

Generation settings are copied into a read-only string dictionary when the job is created, so later caller mutations cannot change the recorded request. Prompt, negative prompt, engine key and optional scene/shot association are captured in the history record. The engine key is a neutral adapter selector, not a ComfyUI node or process identifier.

## Application services

Application responsibilities are split by workflow rather than concentrated in one manager:

- `ProductionProjectService`: project creation, retrieval/listing, metadata updates, scene creation/reordering, activation and archiving.
- `ProductionWorkspaceService`: shot creation/reordering, scene/shot renaming, shot prompt/brief/duration updates, project asset registration and shot-to-asset links.
- `ProductionGenerationService`: generation-job creation, dispatch-reference recording, start/progress/completion/failure/cancellation transitions.
- `GenerationDispatchMapper`: maps a domain job snapshot to the backend-neutral dispatch request. It does not invoke an engine.

Each service loads the aggregate, invokes its domain operations, and saves with the caller's expected repository version. This keeps validation in the domain while keeping persistence and backend calls outside it.

## Application contracts

`IProductionProjectRepository` exposes:

- `GetAsync`: returns null when no project exists.
- `ListAsync`: returns a stable adapter-defined listing.
- `GetVersionedAsync` and `ListVersionedAsync`: return each aggregate with the exact persisted version token, so callers can supply the correct `expectedVersion` on their next mutation.
- `AddAsync`: creates an aggregate and rejects duplicate IDs.
- `SaveAsync(project, expectedVersion, cancellationToken)`: performs an atomic optimistic-concurrency save. An adapter must throw `ProductionConcurrencyException` when the persisted version differs from the caller's expected version.

The version token belongs to the persistence adapter. The domain does not depend on an ORM or database-specific concurrency type. Application reads expose a `ProductionProjectRecord` containing the aggregate and its version; successful writes increment the version and clients should use the returned/current version for subsequent mutations. The current LiteDB adapter stores version 1 on creation and atomically increments it on each successful save.

`IProductionGenerationDispatcher` accepts a `GenerationDispatchRequest` and returns a `GenerationDispatchReceipt` containing an opaque dispatch reference. It receives a cancellation token. Implementations own translation to ComfyUI or another engine, including protocol, HTTP/WebSocket, queue IDs and process lifecycle. None of those types belong in this module.

## Error and cancellation conventions

- Domain invariant violations throw `ProductionDomainException` with a stable `Code`.
- Application-level failures use `ProductionApplicationException` with a stable `Code`.
- Stale persistence writes use `ProductionConcurrencyException`.
- Async application and adapter ports accept a `CancellationToken`; application services forward it to repository operations.
- The application layer uses .NET `TimeProvider` for deterministic timestamps and tests.

## Validation scope

`Tests/ProductionDomainTests.cs` covers ownership, asset reuse, ordering, lifecycle transitions, archive constraints, generation progress and output ownership. `Tests/ProductionApplicationTests.cs` covers deterministic time, repository use cases, expected-version propagation, cancellation and dispatch mapping. These tests require no database, web host, ComfyUI, Python model packages, model weights or GPU.

The tests have been authored but must still be executed in a working checkout or CI run. Durable persistence, dispatcher implementation, API endpoints and production UI are explicitly not part of this phase's implemented scope.


## Durable storage implementation

The current repository adapter is `Studio.Production.Persistence.ProductionProjectRepository`, implemented with the existing LiteDB 5.0.21 dependency. It uses `Production/production.db` beneath the application data directory, one aggregate document per project and a schema catalog. Nested records are persisted together so scene/shot ownership and project-scoped asset references remain in one transaction. Explicit mapping and rehydration preserve every typed ID and validate contiguous ordering and aggregate relationships.

The first schema is version 1. Startup bootstraps the schema catalog and indexes idempotently; unknown newer schema versions fail with `persistence.schema_newer` instead of risking downgrade or data loss. Creation and saves are transactional. Save operations compare the stored version to `expectedVersion` before replacing the aggregate and incrementing the version. Duplicate project IDs, missing projects and stale writes have distinct application/concurrency errors; storage failures expose stable persistence error codes.

The database stores media metadata and opaque storage keys only. Image/video/audio binaries are not embedded in LiteDB. Archive is a retained lifecycle state; this adapter does not implement destructive project or media deletion.

Back up the complete `Production` data directory after a clean application shutdown. Restore it with the application stopped, preserving the database file and any future media directory structure together. The host must pass its existing data directory to `AddProductionPersistence`; this adapter does not invent a second global data root.
