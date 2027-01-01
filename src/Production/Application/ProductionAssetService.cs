using System;
using System.IO;
using System.Linq;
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
        ProductionProject project = await _projects.GetAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
        if (shotId.HasValue && !sceneId.HasValue)
            throw new ProductionDomainException("asset.shot.scene_required", "A shot association requires its scene ID.");
        if (sceneId.HasValue && shotId.HasValue)
            project.FindShot(sceneId.Value, shotId.Value);
        else if (sceneId.HasValue)
            project.FindScene(sceneId.Value);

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
