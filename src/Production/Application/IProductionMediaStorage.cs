using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Studio.Production.Application;

/// <summary>Validated media bytes stored outside the production metadata database.</summary>
public interface IProductionMediaStorage
{
    const long MaximumFileLength = 256L * 1024 * 1024;
    Task<StoredProductionMedia> StoreAsync(Stream source, string originalFileName, CancellationToken cancellationToken, Guid? stableId = null);
    Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}

/// <summary>Immutable metadata returned after a media file has been atomically committed.</summary>
public sealed record StoredProductionMedia(string StorageKey, string FileName, string MediaType, string Sha256, long Length, bool AlreadyExisted = false);

/// <summary>Stable failure from media validation or managed storage.</summary>
public sealed class ProductionMediaStorageException(string code, string message, Exception innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = string.IsNullOrWhiteSpace(code)
        ? throw new ArgumentException("A media storage error code is required.", nameof(code))
        : code;
}
