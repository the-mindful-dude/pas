using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>Coordinates validated media storage with project-owned asset metadata.</summary>
public sealed class ProductionAssetService(IProductionProjectRepository projects, IProductionMediaStorage storage, TimeProvider timeProvider)
{
    private readonly IProductionProjectRepository _projects = projects ?? throw new ArgumentNullException(nameof(projects));
    private readonly IProductionMediaStorage _storage = storage ?? throw new ArgumentNullException(nameof(storage));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<ProductionAsset> ImportAsync(
        ProjectId projectId, Stream content, string fileName, SceneId? sceneId, ShotId? shotId,
        ShotAssetUsage usage, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProjectRecord record = await _projects.GetVersionedAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
        if (record.Version != expectedVersion)
            throw new ProductionConcurrencyException("The project changed after the asset upload form was opened.");
        ProductionProject project = record.Project;
        if (sceneId.HasValue != shotId.HasValue)
            throw new ProductionDomainException("asset.shot.association_incomplete", "A shot association requires both scene and shot IDs; omit both for a project-level asset.");
        if (sceneId.HasValue)
            project.FindShot(sceneId.Value, shotId.Value);

        StoredProductionMedia stored = await _storage.StoreAsync(content, fileName, cancellationToken);
        try
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            ProductionAsset asset = new(AssetId.New(), projectId, GetMediaKind(stored.MediaType), AssetOrigin.Imported,
                stored.StorageKey, now, stored.FileName, stored.MediaType, stored.Sha256);
            project.AddAsset(asset, now);
            if (sceneId.HasValue && shotId.HasValue)
                project.AttachAssetToShot(sceneId.Value, shotId.Value, asset.Id, usage, now);
            await _projects.SaveAsync(project, expectedVersion, cancellationToken);
            return asset;
        }
        catch (Exception operationException)
        {
            try
            {
                await _storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            }
            catch (Exception cleanupException)
            {
                throw new ProductionMediaStorageException("media.rollback.failed",
                    "The asset metadata operation failed and its newly stored media could not be removed.",
                    new AggregateException(operationException, cleanupException));
            }
            throw;
        }
    }

    public async Task<System.Collections.Generic.IReadOnlyList<ProductionAsset>> ListAsync(
        ProjectId projectId, CancellationToken cancellationToken)
    {
        ProductionProject project = await _projects.GetAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
        return project.Assets.OrderByDescending(asset => asset.CreatedUtc).ToArray();
    }

    /// <summary>Returns duplicate groups using verified content hashes; legacy assets without hashes are omitted.</summary>
    public async Task<System.Collections.Generic.IReadOnlyList<System.Collections.Generic.IReadOnlyList<ProductionAsset>>> FindDuplicatesAsync(
        ProjectId projectId, CancellationToken cancellationToken)
    {
        var assets = await ListAsync(projectId, cancellationToken);
        return assets.Where(asset => !string.IsNullOrWhiteSpace(asset.Sha256))
            .GroupBy(asset => (asset.MediaKind, asset.Sha256), EqualityComparer<(AssetMediaKind, string)>.Default)
            .Where(group => group.Count() > 1)
            .Select(group => (System.Collections.Generic.IReadOnlyList<ProductionAsset>)group
                .OrderBy(asset => asset.CreatedUtc).ToArray())
            .ToArray();
    }

    /// <summary>Commits metadata removal before deleting bytes; failed byte deletion is safe to retry.</summary>
    public async Task RemoveAsync(
        ProjectId projectId, AssetId assetId, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProjectRecord record = await _projects.GetVersionedAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
        if (record.Version != expectedVersion)
            throw new ProductionConcurrencyException("The project changed before the asset could be removed.");
        ProductionAsset asset = record.Project.RemoveAsset(assetId, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(record.Project, expectedVersion, cancellationToken);
        try
        {
            await _storage.DeleteAsync(asset.StorageKey, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new ProductionMediaStorageException("media.delete.deferred",
                "The asset was removed from the project, but its media file could not be deleted. Startup orphan reconciliation will retry after the retention period.",
                exception);
        }
    }

    public async Task<ProductionAsset> GetAsync(ProjectId projectId, AssetId assetId, CancellationToken cancellationToken)
    {
        ProductionProject project = await _projects.GetAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
        return project.Assets.FirstOrDefault(item => item.Id == assetId)
            ?? throw new ProductionApplicationException("asset.not_found", "The requested asset does not belong to this project.");
    }

    public async Task<Stream> OpenReadAsync(ProjectId projectId, AssetId assetId, CancellationToken cancellationToken)
    {
        ProductionProject project = await _projects.GetAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
        ProductionAsset asset = project.Assets.FirstOrDefault(item => item.Id == assetId)
            ?? throw new ProductionApplicationException("asset.not_found", "The requested asset does not belong to this project.");
        return await _storage.OpenReadAsync(asset.StorageKey, cancellationToken);
    }

    private static AssetMediaKind GetMediaKind(string mediaType)
        => mediaType.StartsWith("image/", StringComparison.Ordinal) ? AssetMediaKind.Image
            : mediaType.StartsWith("video/", StringComparison.Ordinal) ? AssetMediaKind.Video
            : AssetMediaKind.Audio;
}
