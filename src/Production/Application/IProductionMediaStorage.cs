using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Studio.Production.Application;

/// <summary>Validated media bytes stored outside the production metadata database.</summary>
public interface IProductionMediaStorage
{
    Task<StoredProductionMedia> StoreAsync(Stream source, string originalFileName, CancellationToken cancellationToken);
    Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}

/// <summary>Immutable metadata returned after a media file has been atomically committed.</summary>
public sealed record StoredProductionMedia(string StorageKey, string FileName, string MediaType, string Sha256, long Length);
