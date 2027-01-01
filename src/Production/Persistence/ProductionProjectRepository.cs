
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteDB;
using Studio.Production.Application;
using Studio.Production.Domain;

namespace Studio.Production.Persistence;

/// <summary>LiteDB-backed local repository for complete production project aggregates.</summary>
public sealed class ProductionProjectRepository : IProductionProjectRepository, IDisposable
{
    public const int CurrentSchemaVersion = 2;
    private readonly object _gate = new();
    private readonly LiteDatabase _database;
    private readonly ILiteCollection<ProductionProjectDocument> _projects;
    private bool _disposed;
    public string DatabasePath { get; }

    public ProductionProjectRepository(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("An application data directory is required.", nameof(dataDirectory));
        string directory = Path.Combine(Path.GetFullPath(dataDirectory), "Production");
        Directory.CreateDirectory(directory);
        DatabasePath = Path.Combine(directory, "production.db");
        try
        {
            _database = new LiteDatabase(DatabasePath);
            _projects = _database.GetCollection<ProductionProjectDocument>("projects");
            try
            {
                EnsureSchema();
            }
            catch
            {
                _database.Dispose();
                throw;
            }
        }
        catch (LiteException exception)
        {
            throw new ProductionPersistenceException("persistence.open_failed", "The production database could not be opened or migrated.", exception);
        }
        catch (IOException exception)
        {
            throw new ProductionPersistenceException("persistence.storage_unavailable", "The production data directory is not available.", exception);
        }
    }

    public Task<ProductionProject> GetAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            try
            {
                ProductionProjectDocument document = _projects.FindById(projectId.ToString());
                return Task.FromResult(document is null ? null : ProductionProjectDocumentMapper.ToDomain(document));
            }
            catch (LiteException exception)
            {
                throw new ProductionPersistenceException("persistence.read_failed", "The production project could not be read.", exception);
            }
            catch (ProductionDomainException exception)
            {
                throw new ProductionPersistenceException("persistence.corrupt", "The stored production project violates its domain invariants.", exception);
            }
        }
    }

    public Task<ProductionProjectRecord> GetVersionedAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            try
            {
                ProductionProjectDocument document = _projects.FindById(projectId.ToString());
                return Task.FromResult(document is null ? null : new ProductionProjectRecord(ProductionProjectDocumentMapper.ToDomain(document), document.Version));
            }
            catch (LiteException exception)
            {
                throw new ProductionPersistenceException("persistence.read_failed", "The versioned production project could not be read.", exception);
            }
            catch (ProductionDomainException exception)
            {
                throw new ProductionPersistenceException("persistence.corrupt", "The stored production project violates its domain invariants.", exception);
            }
        }
    }

    public Task<IReadOnlyList<ProductionProjectRecord>> ListVersionedAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            try
            {
                IReadOnlyList<ProductionProjectRecord> result = _projects.FindAll()
                    .OrderByDescending(document => DateTimeOffset.Parse(document.UpdatedUtc, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime)
                    .ThenBy(document => document.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(document => new ProductionProjectRecord(ProductionProjectDocumentMapper.ToDomain(document), document.Version))
                    .ToList()
                    .AsReadOnly();
                return Task.FromResult(result);
            }
            catch (LiteException exception)
            {
                throw new ProductionPersistenceException("persistence.read_failed", "Versioned production projects could not be listed.", exception);
            }
            catch (ProductionDomainException exception)
            {
                throw new ProductionPersistenceException("persistence.corrupt", "A stored production project violates its domain invariants.", exception);
            }
        }
    }

    public Task<IReadOnlyList<ProductionProject>> ListAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            try
            {
                IReadOnlyList<ProductionProject> result = _projects.FindAll()
                    .OrderByDescending(document => DateTimeOffset.Parse(document.UpdatedUtc, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime)
                    .ThenBy(document => document.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(ProductionProjectDocumentMapper.ToDomain)
                    .ToList()
                    .AsReadOnly();
                return Task.FromResult(result);
            }
            catch (LiteException exception)
            {
                throw new ProductionPersistenceException("persistence.read_failed", "Production projects could not be listed.", exception);
            }
            catch (ProductionDomainException exception)
            {
                throw new ProductionPersistenceException("persistence.corrupt", "A stored production project violates its domain invariants.", exception);
            }
        }
    }

    public Task AddAsync(ProductionProject project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            _database.BeginTrans();
            try
            {
                if (_projects.FindById(project.Id.ToString()) is not null)
                    throw new ProductionApplicationException("project.duplicate", "A project with this ID already exists.");
                _projects.Insert(ProductionProjectDocumentMapper.FromDomain(project, 1));
                _database.Commit();
                return Task.CompletedTask;
            }
            catch (LiteException exception)
            {
                _database.Rollback();
                throw new ProductionPersistenceException("persistence.write_failed", "The production project could not be created.", exception);
            }
            catch
            {
                _database.Rollback();
                throw;
            }
        }
    }

    public Task SaveAsync(ProductionProject project, long expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();
        if (expectedVersion < 1)
            throw new ArgumentOutOfRangeException(nameof(expectedVersion), "The expected project version must be at least one.");
        lock (_gate)
        {
            ThrowIfDisposed();
            _database.BeginTrans();
            try
            {
                ProductionProjectDocument existing = _projects.FindById(project.Id.ToString());
                if (existing is null)
                    throw new ProductionApplicationException("project.not_found", "The project no longer exists in durable storage.");
                if (existing.Version != expectedVersion)
                    throw new ProductionConcurrencyException($"Project '{project.Id}' has version {existing.Version}; expected {expectedVersion}.");
                ProductionProjectDocument replacement = ProductionProjectDocumentMapper.FromDomain(project, checked(expectedVersion + 1));
                if (!_projects.Update(replacement))
                    throw new ProductionPersistenceException("persistence.update_failed", "The production project update did not affect a stored record.");
                _database.Commit();
                return Task.CompletedTask;
            }
            catch (LiteException exception)
            {
                _database.Rollback();
                throw new ProductionPersistenceException("persistence.write_failed", "The production project could not be saved.", exception);
            }
            catch
            {
                _database.Rollback();
                throw;
            }
        }
    }

    private void EnsureSchema()
    {
        ILiteCollection<ProductionSchemaDocument> schema = _database.GetCollection<ProductionSchemaDocument>("_schema");
        _database.BeginTrans();
        try
        {
            ProductionSchemaDocument current = schema.FindById(1);
            if (current is not null && current.Version > CurrentSchemaVersion)
                throw new ProductionPersistenceException("persistence.schema_newer", $"Production database schema {current.Version} is newer than supported schema {CurrentSchemaVersion}.");
            _projects.EnsureIndex(document => document.Name);
            _projects.EnsureIndex(document => document.Status);
            _projects.EnsureIndex(document => document.UpdatedUtc);
            schema.Upsert(new ProductionSchemaDocument { Id = 1, Version = CurrentSchemaVersion, AppliedUtc = DateTimeOffset.UtcNow.ToString("O") });
            _database.Commit();
        }
        catch
        {
            _database.Rollback();
            throw;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ProductionProjectRepository));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _database.Dispose();
        }
    }
}

public sealed class ProductionPersistenceException(string code, string message, Exception innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = string.IsNullOrWhiteSpace(code)
        ? throw new ArgumentException("A persistence error code is required.", nameof(code))
        : code;
}

public sealed class ProductionSchemaDocument
{
    public int Id { get; set; }
    public int Version { get; set; }
    public string AppliedUtc { get; set; }
}

public sealed class ProductionProjectDocument
{
    public string Id { get; set; }
    public long Version { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public int Status { get; set; }
    public int? StatusBeforeArchive { get; set; }
    public string CreatedUtc { get; set; }
    public string UpdatedUtc { get; set; }
    public List<ProductionSceneDocument> Scenes { get; set; } = [];
    public List<ProductionAssetDocument> Assets { get; set; } = [];
    public List<ProductionGenerationJobDocument> GenerationJobs { get; set; } = [];
}

public sealed class ProductionSceneDocument
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public int Order { get; set; }
    public int Status { get; set; }
    public int? StatusBeforeProjectArchive { get; set; }
    public List<ProductionShotDocument> Shots { get; set; } = [];
}

public sealed class ProductionShotDocument
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string CreativeBrief { get; set; }
    public string Prompt { get; set; }
    public string NegativePrompt { get; set; }
    public int? DurationMilliseconds { get; set; }
    public int Order { get; set; }
    public int Status { get; set; }
    public int? StatusBeforeProjectArchive { get; set; }
    public List<ProductionShotAssetDocument> Assets { get; set; } = [];
}

public sealed class ProductionShotAssetDocument
{
    public string AssetId { get; set; }
    public int Usage { get; set; }
    public int Order { get; set; }
}

public sealed class ProductionAssetDocument
{
    public string Id { get; set; }
    public int MediaKind { get; set; }
    public int Origin { get; set; }
    public string StorageKey { get; set; }
    public string FileName { get; set; }
    public string MediaType { get; set; }
    public string Sha256 { get; set; }
    public string CreatedUtc { get; set; }
}

public sealed class ProductionSettingDocument
{
    public string Key { get; set; }
    public string Value { get; set; }
}

public sealed class ProductionGenerationJobDocument
{
    public string Id { get; set; }
    public string SceneId { get; set; }
    public string ShotId { get; set; }
    public string EngineKey { get; set; }
    public string Prompt { get; set; }
    public string NegativePrompt { get; set; }
    public List<ProductionSettingDocument> Settings { get; set; } = [];
    public List<string> OutputAssetIds { get; set; } = [];
    public int Status { get; set; }
    public int Progress { get; set; }
    public string DispatchReference { get; set; }
    public string ErrorCode { get; set; }
    public string ErrorMessage { get; set; }
    public string CreatedUtc { get; set; }
    public string StartedUtc { get; set; }
    public string UpdatedUtc { get; set; }
    public string FinishedUtc { get; set; }
}

/// <summary>Explicit mapping keeps LiteDB/BSON concerns outside the production domain model.</summary>
internal static class ProductionProjectDocumentMapper
{
    public static ProductionProjectDocument FromDomain(ProductionProject project, long version)
        => new()
        {
            Id = project.Id.ToString(),
            Version = version,
            Name = project.Name,
            Description = project.Description,
            Status = (int)project.Status,
            StatusBeforeArchive = project.StatusBeforeArchive.HasValue ? (int)project.StatusBeforeArchive.Value : null,
            CreatedUtc = Format(project.CreatedUtc),
            UpdatedUtc = Format(project.UpdatedUtc),
            Assets = project.Assets.Select(asset => new ProductionAssetDocument
            {
                Id = asset.Id.ToString(), MediaKind = (int)asset.MediaKind, Origin = (int)asset.Origin,
                StorageKey = asset.StorageKey, FileName = asset.FileName, MediaType = asset.MediaType,
                Sha256 = asset.Sha256, CreatedUtc = Format(asset.CreatedUtc)
            }).ToList(),
            Scenes = project.Scenes.Select(scene => new ProductionSceneDocument
            {
                Id = scene.Id.ToString(), Name = scene.Name, Description = scene.Description,
                Order = scene.Order, Status = (int)scene.Status,
                StatusBeforeProjectArchive = scene.StatusBeforeProjectArchive.HasValue ? (int)scene.StatusBeforeProjectArchive.Value : null,
                Shots = scene.Shots.Select(shot => new ProductionShotDocument
                {
                    Id = shot.Id.ToString(), Name = shot.Name, CreativeBrief = shot.CreativeBrief,
                    Prompt = shot.Prompt, NegativePrompt = shot.NegativePrompt,
                    DurationMilliseconds = shot.DurationMilliseconds, Order = shot.Order, Status = (int)shot.Status,
                    StatusBeforeProjectArchive = shot.StatusBeforeProjectArchive.HasValue ? (int)shot.StatusBeforeProjectArchive.Value : null,
                    Assets = shot.Assets.Select(link => new ProductionShotAssetDocument
                    {
                        AssetId = link.AssetId.ToString(), Usage = (int)link.Usage, Order = link.Order
                    }).ToList()
                }).ToList()
            }).ToList(),
            GenerationJobs = project.GenerationJobs.Select(job => new ProductionGenerationJobDocument
            {
                Id = job.Id.ToString(), SceneId = job.SceneId?.ToString(), ShotId = job.ShotId?.ToString(),
                EngineKey = job.EngineKey, Prompt = job.Prompt, NegativePrompt = job.NegativePrompt,
                Settings = job.Settings.Select(pair => new ProductionSettingDocument { Key = pair.Key, Value = pair.Value }).ToList(),
                OutputAssetIds = job.OutputAssetIds.Select(id => id.ToString()).ToList(),
                Status = (int)job.Status, Progress = job.Progress, DispatchReference = job.DispatchReference,
                ErrorCode = job.ErrorCode, ErrorMessage = job.ErrorMessage,
                CreatedUtc = Format(job.CreatedUtc), StartedUtc = FormatNullable(job.StartedUtc),
                UpdatedUtc = Format(job.UpdatedUtc), FinishedUtc = FormatNullable(job.FinishedUtc)
            }).ToList()
        };

    public static ProductionProject ToDomain(ProductionProjectDocument document)
    {
        ProjectId projectId = new(Guid.Parse(document.Id));
        DateTimeOffset created = Parse(document.CreatedUtc);
        DateTimeOffset updated = Parse(document.UpdatedUtc);
        ProductionProject project = new(projectId, document.Name, created, document.Description);

        foreach (ProductionAssetDocument asset in document.Assets ?? [])
            project.AddAsset(new ProductionAsset(new AssetId(Guid.Parse(asset.Id)), projectId,
                (AssetMediaKind)asset.MediaKind, (AssetOrigin)asset.Origin, asset.StorageKey,
                Parse(asset.CreatedUtc), asset.FileName, asset.MediaType, asset.Sha256), updated);

        List<(ProductionSceneDocument Document, ProductionScene Scene)> scenes = [];
        foreach (ProductionSceneDocument sceneDocument in (document.Scenes ?? []).OrderBy(scene => scene.Order))
        {
            SceneId sceneId = new(Guid.Parse(sceneDocument.Id));
            ProductionScene scene = project.RestoreScene(sceneId, sceneDocument.Name, sceneDocument.Order);
            project.UpdateSceneDescription(scene.Id, sceneDocument.Description, updated);
            scenes.Add((sceneDocument, scene));

            foreach (ProductionShotDocument shotDocument in (sceneDocument.Shots ?? []).OrderBy(shot => shot.Order))
            {
                ShotId shotId = new(Guid.Parse(shotDocument.Id));
                ProductionShot shot = project.RestoreShot(scene.Id, shotId, shotDocument.Name, shotDocument.Order);
                project.UpdateShotBrief(scene.Id, shot.Id, shotDocument.CreativeBrief, updated);
                project.UpdateShotPrompts(scene.Id, shot.Id, shotDocument.Prompt, shotDocument.NegativePrompt, updated);
                if (shotDocument.DurationMilliseconds.HasValue)
                    project.SetShotDuration(scene.Id, shot.Id, shotDocument.DurationMilliseconds, updated);
                int expectedAssetOrder = 0;
                foreach (ProductionShotAssetDocument link in (shotDocument.Assets ?? []).OrderBy(item => item.Order))
                {
                    if (link.Order != expectedAssetOrder++)
                        throw new ProductionDomainException("persistence.asset_order.invalid", "Stored shot asset ordering is not contiguous.");
                    project.AttachAssetToShot(scene.Id, shot.Id, new AssetId(Guid.Parse(link.AssetId)), (ShotAssetUsage)link.Usage, updated);
                }
            }
        }

        foreach (ProductionGenerationJobDocument jobDocument in document.GenerationJobs ?? [])
        {
            SceneId? sceneId = string.IsNullOrEmpty(jobDocument.SceneId) ? null : new SceneId(Guid.Parse(jobDocument.SceneId));
            ShotId? shotId = string.IsNullOrEmpty(jobDocument.ShotId) ? null : new ShotId(Guid.Parse(jobDocument.ShotId));
            GenerationJobId jobId = new(Guid.Parse(jobDocument.Id));
            ProductionGenerationJob job = project.RestoreGenerationJob(jobId, jobDocument.EngineKey,
                jobDocument.Prompt, jobDocument.NegativePrompt, (jobDocument.Settings ?? []).ToDictionary(setting => setting.Key, setting => setting.Value, StringComparer.Ordinal),
                Parse(jobDocument.CreatedUtc), Parse(jobDocument.UpdatedUtc), sceneId, shotId);

            if (!string.IsNullOrWhiteSpace(jobDocument.DispatchReference))
                project.SetGenerationDispatchReference(job.Id, jobDocument.DispatchReference, Parse(jobDocument.UpdatedUtc));
            GenerationJobStatus status = (GenerationJobStatus)jobDocument.Status;
            bool hasStarted = !string.IsNullOrEmpty(jobDocument.StartedUtc);
            if (status is GenerationJobStatus.Running or GenerationJobStatus.Succeeded || (status is GenerationJobStatus.Failed or GenerationJobStatus.Cancelled) && hasStarted)
                project.StartGenerationJob(job.Id, Parse(jobDocument.StartedUtc));
            if (job.Status == GenerationJobStatus.Running && jobDocument.Progress > 0 && status != GenerationJobStatus.Succeeded)
                project.ReportGenerationProgress(job.Id, Math.Min(jobDocument.Progress, 99), Parse(jobDocument.UpdatedUtc));
            if (status == GenerationJobStatus.Succeeded)
                project.CompleteGenerationJob(job.Id, (jobDocument.OutputAssetIds ?? []).Select(value => new AssetId(Guid.Parse(value))), Parse(jobDocument.FinishedUtc ?? jobDocument.UpdatedUtc));
            else if (status == GenerationJobStatus.Failed)
                project.FailGenerationJob(job.Id, jobDocument.ErrorCode, jobDocument.ErrorMessage, Parse(jobDocument.FinishedUtc ?? jobDocument.UpdatedUtc));
            else if (status == GenerationJobStatus.Cancelled)
                project.CancelGenerationJob(job.Id, Parse(jobDocument.FinishedUtc ?? jobDocument.UpdatedUtc));
            job.RestoreUpdatedUtc(Parse(jobDocument.UpdatedUtc));
        }

        foreach ((ProductionSceneDocument sceneDocument, ProductionScene scene) in scenes)
        {
            foreach (ProductionShotDocument shotDocument in sceneDocument.Shots ?? [])
                RestoreShotStatus(project, scene.Id, new ShotId(Guid.Parse(shotDocument.Id)),
                    (ShotStatus)(shotDocument.StatusBeforeProjectArchive ?? shotDocument.Status), updated);
            SceneStatus status = (SceneStatus)(sceneDocument.StatusBeforeProjectArchive ?? sceneDocument.Status);
            if (status == SceneStatus.InProgress) project.MarkSceneInProgress(scene.Id, updated);
            else if (status == SceneStatus.Complete) project.MarkSceneComplete(scene.Id, updated);
            else if (status == SceneStatus.Archived) project.ArchiveScene(scene.Id, updated);
        }

        ProjectStatus storedStatus = (ProjectStatus)(document.StatusBeforeArchive ?? document.Status);
        if (storedStatus == ProjectStatus.Active) project.Activate(updated);
        if ((ProjectStatus)document.Status == ProjectStatus.Archived)
        {
            if (document.StatusBeforeArchive.HasValue) project.Archive(updated);
            else project.RestoreLegacyArchived();
        }
        project.RestoreUpdatedUtc(updated);
        return project;
    }

    private static void RestoreShotStatus(ProductionProject project, SceneId sceneId, ShotId shotId, ShotStatus status, DateTimeOffset now)
    {
        if (status is ShotStatus.Ready or ShotStatus.Generating or ShotStatus.Generated or ShotStatus.Approved or ShotStatus.Rejected)
            project.MarkShotReady(sceneId, shotId, now);
        if (status is ShotStatus.Generating or ShotStatus.Generated or ShotStatus.Approved or ShotStatus.Rejected)
            project.MarkShotGenerating(sceneId, shotId, now);
        if (status is ShotStatus.Generated or ShotStatus.Approved or ShotStatus.Rejected)
            project.MarkShotGenerated(sceneId, shotId, now);
        if (status == ShotStatus.Approved) project.ApproveShot(sceneId, shotId, now);
        else if (status == ShotStatus.Rejected) project.RejectShot(sceneId, shotId, now);
        else if (status == ShotStatus.Archived) project.ArchiveShot(sceneId, shotId, now);
    }

    private static string Format(DateTimeOffset value) => value.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
    private static string FormatNullable(DateTimeOffset? value) => value.HasValue ? Format(value.Value) : null;
    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None);
}
