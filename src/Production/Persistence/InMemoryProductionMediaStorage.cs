using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Application;

namespace Studio.Production.Persistence;

/// <summary>Process-local media storage used when the host's NoPersist mode is enabled.</summary>
public sealed class InMemoryProductionMediaStorage : IProductionMediaStorage
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private readonly long _maximumFileLength;

    public InMemoryProductionMediaStorage(long maximumFileLength = IProductionMediaStorage.MaximumFileLength)
    {
        if (maximumFileLength <= 0 || maximumFileLength > IProductionMediaStorage.MaximumFileLength)
            throw new ArgumentOutOfRangeException(nameof(maximumFileLength));
        _maximumFileLength = maximumFileLength;
    }

    public async Task<StoredProductionMedia> StoreAsync(Stream source, string originalFileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead) throw new ProductionMediaStorageException("media.stream.unreadable", "The supplied media stream cannot be read.");
        using MemoryStream output = new();
        byte[] buffer = new byte[81920];
        byte[] prefix = new byte[16];
        int prefixLength = 0;
        while (true)
        {
            int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (read == 0) break;
            if (output.Length + read > _maximumFileLength)
                throw new ProductionMediaStorageException("media.file.too_large", "The uploaded media file exceeds the configured media size limit.");
            if (prefixLength < prefix.Length)
            {
                int take = Math.Min(prefix.Length - prefixLength, read);
                Buffer.BlockCopy(buffer, 0, prefix, prefixLength, take);
                prefixLength += take;
            }
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
        if (output.Length == 0) throw new ProductionMediaStorageException("media.file.empty", "The uploaded media file is empty.");
        (string mediaType, string extension) = FileProductionMediaStorage.DetectMedia(prefix, prefixLength);
        string id = Guid.NewGuid().ToString("N");
        string key = "media/" + id + extension;
        byte[] bytes = output.ToArray();
        if (!_files.TryAdd(key, bytes)) throw new ProductionMediaStorageException("media.storage.collision", "A media storage key collision occurred.");
        string safeName = FileProductionMediaStorage.SanitizeFileName(originalFileName);
        string normalizedName = Path.GetFileNameWithoutExtension(safeName) + extension;
        return new StoredProductionMedia(key, normalizedName, mediaType,
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.LongLength);
    }

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_files.TryGetValue(storageKey ?? "", out byte[] bytes))
            throw new ProductionMediaStorageException("media.file.missing", "The stored media file is missing.");
        return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _files.TryRemove(storageKey ?? "", out _);
        return Task.CompletedTask;
    }
}
