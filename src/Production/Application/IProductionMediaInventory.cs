using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Studio.Production.Application;

/// <summary>Read-only inventory of managed media objects, separate from byte access and mutation.</summary>
public interface IProductionMediaInventory
{
    Task<IReadOnlyList<StoredProductionMediaInfo>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>Metadata required to make conservative retention decisions for a managed media object.</summary>
public sealed record StoredProductionMediaInfo(string StorageKey, long Length, DateTimeOffset LastModifiedUtc);
