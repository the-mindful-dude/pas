using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Domain;

namespace Studio.Production.Application;

public sealed record ProductionAssetIntegrityItem(
    string AssetId,
    string FileName,
    string MediaKind,
    ProductionMediaIntegrityStatus Status,
    long? ActualLength,
    string ActualMediaType,
    string ActualSha256,
    string Detail);

public sealed record ProductionAssetIntegrityReport(
    string ProjectId,
    long ProjectVersion,
    DateTimeOffset CheckedUtc,
    int Total,
    int Healthy,
    int Missing,
    int Unreadable,
    int InvalidFormat,
    int HashMismatch,
    int MetadataMismatch,
    IReadOnlyList<ProductionAssetIntegrityItem> Assets);

/// <summary>Verifies registered project media without exposing storage paths or mutating assets.</summary>
public sealed class ProductionAssetIntegrityService(
    IProductionProjectRepository projects,
    IProductionMediaIntegrityReader reader,
    TimeProvider timeProvider)
{
    private readonly IProductionProjectRepository _projects = projects ?? throw new ArgumentNullException(nameof(projects));
    private readonly IProductionMediaIntegrityReader _reader = reader ?? throw new ArgumentNullException(nameof(reader));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<ProductionAssetIntegrityReport> InspectProjectAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        ProductionProjectRecord record = await _projects.GetVersionedAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");

        List<ProductionAssetIntegrityItem> results = new(record.Project.Assets.Count);
        foreach (ProductionAsset asset in record.Project.Assets.OrderBy(item => item.CreatedUtc))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ProductionMediaInspection inspection = await _reader.InspectAsync(
                asset.StorageKey, asset.MediaType, asset.Sha256, cancellationToken);
            results.Add(new ProductionAssetIntegrityItem(
                asset.Id.ToString(), asset.FileName, asset.MediaKind.ToString(), inspection.Status,
                inspection.ActualLength, inspection.ActualMediaType, inspection.ActualSha256, inspection.Detail));
        }

        int Count(ProductionMediaIntegrityStatus status) => results.Count(item => item.Status == status);
        return new ProductionAssetIntegrityReport(
            projectId.ToString(), record.Version, _timeProvider.GetUtcNow(), results.Count,
            Count(ProductionMediaIntegrityStatus.Healthy), Count(ProductionMediaIntegrityStatus.Missing),
            Count(ProductionMediaIntegrityStatus.Unreadable), Count(ProductionMediaIntegrityStatus.InvalidFormat),
            Count(ProductionMediaIntegrityStatus.HashMismatch), Count(ProductionMediaIntegrityStatus.MetadataMismatch),
            results.AsReadOnly());
    }
}
