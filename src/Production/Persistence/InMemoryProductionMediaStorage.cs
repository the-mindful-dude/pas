using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Application;

namespace Studio.Production.Persistence;

/// <summary>Process-local media storage used when the host's NoPersist mode is enabled.</summary>
public sealed class InMemoryProductionMediaStorage : IProductionMediaStorage, IProductionMediaIntegrityReader
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private readonly long _maximumFileLength;

    public InMemoryProductionMediaStorage(long maximumFileLength = IProductionMediaStorage.MaximumFileLength)
    {
        if (maximumFileLength <= 0 || maximumFileLength > IProductionMediaStorage.MaximumFileLength)
            throw new ArgumentOutOfRangeException(nameof(maximumFileLength));
        _maximumFileLength = maximumFileLength;
    }

    public async Task<StoredProductionMedia> StoreAsync(Stream source, string originalFileName, CancellationToken cancellationToken, Guid? stableId = null)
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
        if (stableId.HasValue && stableId.Value == Guid.Empty)
            throw new ProductionMediaStorageException("media.storage_key.invalid", "A stable media ID cannot be empty.");
        string id = (stableId ?? Guid.NewGuid()).ToString("N");
        string key = "media/" + id + extension;
        byte[] bytes = output.ToArray();
        if (stableId.HasValue)
        {
            foreach (var existing in _files)
            {
                if (existing.Key.StartsWith("media/" + id + ".", StringComparison.Ordinal))
                {
                    if (!string.Equals(existing.Key, key, StringComparison.Ordinal))
                        throw new ProductionMediaStorageException("media.storage.idempotency_conflict",
                            "The stable media identity was already stored with a different detected media format.");
                    if (!existing.Value.AsSpan().SequenceEqual(bytes))
                        throw new ProductionMediaStorageException("media.storage.idempotency_conflict",
                            "The stable media identity was already stored with different media bytes.");
                    string existingName = Path.GetFileNameWithoutExtension(FileProductionMediaStorage.SanitizeFileName(originalFileName)) + extension;
                    return new StoredProductionMedia(key, existingName, mediaType,
                        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.LongLength, AlreadyExisted: true);
                }
            }
        }
        if (!_files.TryAdd(key, bytes))
        {
            if (stableId.HasValue && _files.TryGetValue(key, out byte[] concurrentBytes)
                && concurrentBytes.AsSpan().SequenceEqual(bytes))
            {
                string retryName = Path.GetFileNameWithoutExtension(FileProductionMediaStorage.SanitizeFileName(originalFileName)) + extension;
                return new StoredProductionMedia(key, retryName, mediaType,
                    Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.LongLength, AlreadyExisted: true);
            }
            throw new ProductionMediaStorageException("media.storage.idempotency_conflict", "A stable media storage key was concurrently written with different bytes.");
        }
        string safeName = FileProductionMediaStorage.SanitizeFileName(originalFileName);
        string normalizedName = Path.GetFileNameWithoutExtension(safeName) + extension;
        return new StoredProductionMedia(key, normalizedName, mediaType,
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.LongLength);
    }

    public async Task<ProductionMediaInspection> InspectAsync(
        string storageKey, string expectedMediaType, string expectedSha256, CancellationToken cancellationToken)
    {
        try
        {
            await using Stream input = await OpenReadAsync(storageKey, cancellationToken);
            using MemoryStream copy = new();
            await input.CopyToAsync(copy, cancellationToken);
            byte[] bytes = copy.ToArray();
            string actualHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            string actualType;
            try { actualType = FileProductionMediaStorage.DetectMedia(bytes.AsSpan(0, Math.Min(bytes.Length, 16)).ToArray(), Math.Min(bytes.Length, 16)).MediaType; }
            catch (ProductionMediaStorageException exception) when (exception.Code == "media.file.unsupported")
            {
                return new ProductionMediaInspection(ProductionMediaIntegrityStatus.InvalidFormat, bytes.LongLength,
                    null, actualHash, "The stored bytes do not match a supported media signature.");
            }
            if (!string.IsNullOrWhiteSpace(expectedSha256) && !string.Equals(expectedSha256, actualHash, StringComparison.OrdinalIgnoreCase))
                return new ProductionMediaInspection(ProductionMediaIntegrityStatus.HashMismatch, bytes.LongLength, actualType, actualHash,
                    "The stored bytes do not match the SHA-256 recorded in project metadata.");
            if (!string.Equals(expectedMediaType, actualType, StringComparison.OrdinalIgnoreCase))
                return new ProductionMediaInspection(ProductionMediaIntegrityStatus.MetadataMismatch, bytes.LongLength, actualType, actualHash,
                    "The detected media format differs from the media type recorded in project metadata.");
            return new ProductionMediaInspection(ProductionMediaIntegrityStatus.Healthy, bytes.LongLength, actualType, actualHash,
                "Media bytes, signature and recorded metadata agree.");
        }
        catch (ProductionMediaStorageException exception) when (exception.Code == "media.file.missing")
        {
            return new ProductionMediaInspection(ProductionMediaIntegrityStatus.Missing, Detail: "The registered media file is missing.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new ProductionMediaInspection(ProductionMediaIntegrityStatus.Unreadable, Detail: "The registered media file could not be read.");
        }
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
