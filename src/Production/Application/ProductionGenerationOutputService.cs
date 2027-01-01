using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>
/// Coordinates backend output ingestion with the durable generation lifecycle.
/// A backend-provided output identity is converted to a deterministic storage ID so
/// retries reuse the same file and the generation service's existing asset identity.
/// </summary>
public sealed class ProductionGenerationOutputService(IProductionMediaStorage storage, ProductionGenerationService generation)
{
    private readonly IProductionMediaStorage _storage = storage ?? throw new ArgumentNullException(nameof(storage));
    private readonly ProductionGenerationService _generation = generation ?? throw new ArgumentNullException(nameof(generation));

    public async Task<ProductionAsset> ImportOutputAsync(
        ProjectId projectId, GenerationJobId jobId, string outputIdentity, Stream content,
        string fileName, long expectedVersion, CancellationToken cancellationToken)
    {
        if (projectId.IsEmpty) throw new ProductionDomainException("project.id.empty", "A project ID is required.");
        if (jobId.IsEmpty) throw new ProductionDomainException("generation.id.invalid", "A generation job ID is required.");
        if (string.IsNullOrWhiteSpace(outputIdentity) || outputIdentity.Trim().Length > 256)
            throw new ProductionDomainException("generation.output.identity.invalid", "A backend output identity between 1 and 256 characters is required.");

        Guid stableStorageId = CreateStableStorageId(projectId, jobId, outputIdentity.Trim());
        StoredProductionMedia stored = await _storage.StoreAsync(content, fileName, cancellationToken, stableStorageId);
        try
        {
            AssetMediaKind mediaKind = stored.MediaType.StartsWith("image/", StringComparison.Ordinal) ? AssetMediaKind.Image
                : stored.MediaType.StartsWith("video/", StringComparison.Ordinal) ? AssetMediaKind.Video
                : AssetMediaKind.Audio;
            return await _generation.RegisterOutputAssetAsync(projectId, mediaKind, stored.StorageKey,
                stored.FileName, stored.MediaType, stored.Sha256, jobId, expectedVersion, cancellationToken);
        }
        catch (Exception operationException)
        {
            if (!stored.AlreadyExisted)
            {
                try
                {
                    await _storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                }
                catch (Exception cleanupException)
                {
                    throw new ProductionMediaStorageException("media.rollback.failed",
                        "The generation output could not be registered and its newly stored media could not be removed.",
                        new AggregateException(operationException, cleanupException));
                }
            }
            throw;
        }
    }

    private static Guid CreateStableStorageId(ProjectId projectId, GenerationJobId jobId, string outputIdentity)
    {
        string identity = projectId + "|" + jobId + "|" + outputIdentity;
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return new Guid(digest.AsSpan(0, 16));
    }
}
