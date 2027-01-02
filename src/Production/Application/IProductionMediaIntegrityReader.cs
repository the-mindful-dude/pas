using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Studio.Production.Application;

public enum ProductionMediaIntegrityStatus
{
    Healthy,
    Missing,
    Unreadable,
    InvalidFormat,
    HashMismatch,
    MetadataMismatch
}

public sealed record ProductionMediaInspection(
    ProductionMediaIntegrityStatus Status,
    long? ActualLength = null,
    string ActualMediaType = null,
    string ActualSha256 = null,
    string Detail = null);

/// <summary>Read-only byte-level integrity inspection; never changes stored media.</summary>
public interface IProductionMediaIntegrityReader
{
    Task<ProductionMediaInspection> InspectAsync(
        string storageKey, string expectedMediaType, string expectedSha256, CancellationToken cancellationToken);
}
