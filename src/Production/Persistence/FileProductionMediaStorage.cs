using System;
using System.Buffers;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Application;

namespace Studio.Production.Persistence;

/// <summary>
/// Local media store. It accepts only recognized media signatures, writes to a same-volume
/// temporary file, and atomically renames only after size and SHA-256 validation complete.
/// </summary>
public sealed class FileProductionMediaStorage : IProductionMediaStorage, IProductionMediaInventory, IProductionMediaIntegrityReader
{
    private readonly string _root;
    private readonly long _maximumFileLength;
    private static readonly string[] Extensions = [".png", ".jpg", ".gif", ".webp", ".mp4", ".webm", ".wav", ".mp3"];

    public FileProductionMediaStorage(string dataDirectory, long maximumFileLength = IProductionMediaStorage.MaximumFileLength)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("An application data directory is required.", nameof(dataDirectory));
        if (maximumFileLength <= 0 || maximumFileLength > IProductionMediaStorage.MaximumFileLength)
            throw new ArgumentOutOfRangeException(nameof(maximumFileLength));
        _maximumFileLength = maximumFileLength;
        _root = Path.Combine(Path.GetFullPath(dataDirectory), "Production", "Media");
        Directory.CreateDirectory(_root);
    }

    public async Task<StoredProductionMedia> StoreAsync(Stream source, string originalFileName, CancellationToken cancellationToken, Guid? stableId = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead) throw new ProductionMediaStorageException("media.stream.unreadable", "The supplied media stream cannot be read.");
        string safeName = SanitizeFileName(originalFileName);
        if (stableId.HasValue && stableId.Value == Guid.Empty)
            throw new ProductionMediaStorageException("media.storage_key.invalid", "A stable media ID cannot be empty.");
        string id = (stableId ?? Guid.NewGuid()).ToString("N");
        string temporaryPath = Path.Combine(_root, "." + Guid.NewGuid().ToString("N") + ".tmp");
        string storageKey = null;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (FileStream output = new(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                long length = 0;
                byte[] prefix = new byte[16];
                int prefixLength = 0;
                while (true)
                {
                    int read;
                    try
                    {
                        read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                    }
                    catch (IOException exception)
                    {
                        throw new ProductionMediaStorageException("media.stream.read_failed",
                            "The supplied media stream failed while being read. Check the upload source and retry.", exception);
                    }
                    if (read == 0) break;
                    length = checked(length + read);
                    if (length > _maximumFileLength)
                        throw new ProductionMediaStorageException("media.file.too_large", $"Media files cannot exceed {_maximumFileLength} bytes.");
                    if (prefixLength < prefix.Length)
                    {
                        int take = Math.Min(prefix.Length - prefixLength, read);
                        Buffer.BlockCopy(buffer, 0, prefix, prefixLength, take);
                        prefixLength += take;
                    }
                    hash.AppendData(buffer, 0, read);
                    try
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    }
                    catch (IOException exception)
                    {
                        throw CreateStorageWriteException(exception);
                    }
                }
                if (length == 0) throw new ProductionMediaStorageException("media.file.empty", "The uploaded media file is empty.");
                (string mediaType, string extension) = DetectMedia(prefix, prefixLength);
                try
                {
                    await output.FlushAsync(cancellationToken);
                }
                catch (IOException exception)
                {
                    throw CreateStorageWriteException(exception);
                }
                storageKey = "media/" + id + extension;
                string finalPath = ResolvePath(storageKey);
                output.Close();
                string digest = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                string normalizedName = Path.GetFileNameWithoutExtension(safeName) + extension;

                if (stableId.HasValue)
                {
                    foreach (string existingPath in Directory.EnumerateFiles(_root, id + ".*"))
                    {
                        if (!string.Equals(Path.GetExtension(existingPath), extension, StringComparison.Ordinal))
                            throw new ProductionMediaStorageException("media.storage.idempotency_conflict",
                                "The stable media identity was already stored with a different detected media format.");
                    }
                }

                if (File.Exists(finalPath))
                {
                    if (!stableId.HasValue || !ExistingFileMatches(finalPath, length, digest))
                        throw new ProductionMediaStorageException("media.storage.idempotency_conflict",
                            "The stable media identity was already stored with different media bytes.");
                    File.Delete(temporaryPath);
                    return new StoredProductionMedia(storageKey, normalizedName, mediaType, digest, length, AlreadyExisted: true);
                }

                try
                {
                    File.Move(temporaryPath, finalPath, overwrite: false);
                }
                catch (IOException) when (stableId.HasValue && File.Exists(finalPath))
                {
                    if (!ExistingFileMatches(finalPath, length, digest))
                        throw new ProductionMediaStorageException("media.storage.idempotency_conflict",
                            "The stable media identity was concurrently stored with different media bytes.");
                    File.Delete(temporaryPath);
                    return new StoredProductionMedia(storageKey, normalizedName, mediaType, digest, length, AlreadyExisted: true);
                }
                return new StoredProductionMedia(storageKey, normalizedName, mediaType, digest, length);
            }
        }
        catch (ProductionMediaStorageException)
        {
            TryDeleteTemporaryFile(temporaryPath);
            throw;
        }
        catch (IOException exception)
        {
            TryDeleteTemporaryFile(temporaryPath);
            throw CreateStorageWriteException(exception);
        }
        catch
        {
            TryDeleteTemporaryFile(temporaryPath);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private static ProductionMediaStorageException CreateStorageWriteException(IOException exception)
    {
        int nativeCode = exception.HResult & 0xFFFF;
        if (nativeCode is 28 or 39 or 112)
            return new ProductionMediaStorageException("media.storage.disk_full",
                "PAS could not write the media because the storage volume is full. Free disk space on the PAS data volume, then retry the upload. Existing project media was not intentionally replaced.", exception);
        return new ProductionMediaStorageException("media.storage.write_failed",
            "PAS could not write the media to its storage volume. Check disk availability and file permissions, then retry.", exception);
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = ResolvePath(storageKey);
        if (!File.Exists(path))
            throw new ProductionMediaStorageException("media.file.missing", "The stored media file is missing.");
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }

    public async Task<ProductionMediaInspection> InspectAsync(
        string storageKey, string expectedMediaType, string expectedSha256, CancellationToken cancellationToken)
    {
        Stream input;
        try
        {
            input = await OpenReadAsync(storageKey, cancellationToken);
        }
        catch (ProductionMediaStorageException exception) when (exception.Code == "media.file.missing")
        {
            return new ProductionMediaInspection(ProductionMediaIntegrityStatus.Missing, Detail: "The registered media file is missing.");
        }
        catch (ProductionMediaStorageException exception) when (exception.Code == "media.storage_key.invalid")
        {
            return new ProductionMediaInspection(ProductionMediaIntegrityStatus.Unreadable,
                Detail: "The registered media reference is invalid. Restore project metadata from a verified backup.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new ProductionMediaInspection(ProductionMediaIntegrityStatus.Unreadable, Detail: "The registered media file could not be read. Check storage availability and file permissions.");
        }

        await using (input)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
            byte[] prefix = new byte[16];
            int prefixLength = 0;
            long length = 0;
            try
            {
                while (true)
                {
                    int read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                    if (read == 0) break;
                    length = checked(length + read);
                    if (length > _maximumFileLength)
                        return new ProductionMediaInspection(ProductionMediaIntegrityStatus.InvalidFormat,
                            length, Detail: "The stored media exceeds the supported size limit.");
                    if (prefixLength < prefix.Length)
                    {
                        int take = Math.Min(prefix.Length - prefixLength, read);
                        Buffer.BlockCopy(buffer, 0, prefix, prefixLength, take);
                        prefixLength += take;
                    }
                    hash.AppendData(buffer, 0, read);
                }
                if (length == 0)
                    return new ProductionMediaInspection(ProductionMediaIntegrityStatus.InvalidFormat, 0,
                        Detail: "The stored media file is empty.");

                string actualHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                string actualType;
                try { actualType = DetectMedia(prefix, prefixLength).MediaType; }
                catch (ProductionMediaStorageException exception) when (exception.Code == "media.file.unsupported")
                {
                    return new ProductionMediaInspection(ProductionMediaIntegrityStatus.InvalidFormat,
                        length, null, actualHash, "The stored bytes do not match a supported media signature.");
                }

                if (!string.IsNullOrWhiteSpace(expectedSha256)
                    && !string.Equals(expectedSha256, actualHash, StringComparison.OrdinalIgnoreCase))
                    return new ProductionMediaInspection(ProductionMediaIntegrityStatus.HashMismatch,
                        length, actualType, actualHash, "The stored bytes do not match the SHA-256 recorded in project metadata.");
                if (!string.Equals(expectedMediaType, actualType, StringComparison.OrdinalIgnoreCase))
                    return new ProductionMediaInspection(ProductionMediaIntegrityStatus.MetadataMismatch,
                        length, actualType, actualHash, "The detected media format differs from the media type recorded in project metadata.");
                return new ProductionMediaInspection(ProductionMediaIntegrityStatus.Healthy,
                    length, actualType, actualHash, "Media bytes, signature and recorded metadata agree.");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return new ProductionMediaInspection(ProductionMediaIntegrityStatus.Unreadable,
                    length, Detail: "The registered media file could not be read completely. Check storage availability and file permissions.");
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            }
        }
    }

    public Task<IReadOnlyList<StoredProductionMediaInfo>> ListAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        List<StoredProductionMediaInfo> files = new();
        foreach (string path in Directory.EnumerateFiles(_root, "*", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = Path.GetFileName(path);
            if (name.StartsWith(".", StringComparison.Ordinal) || !TryGetStorageKey(name, out string storageKey))
                continue;
            FileInfo info = new(path);
            if (!info.Exists || (info.Attributes & FileAttributes.Directory) != 0)
                continue;
            files.Add(new StoredProductionMediaInfo(storageKey, info.Length, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)));
        }
        IReadOnlyList<StoredProductionMediaInfo> result = files
            .OrderBy(item => item.LastModifiedUtc)
            .ToList()
            .AsReadOnly();
        return Task.FromResult(result);
    }

    public Task<TemporaryMediaCleanupResult> CleanupTemporaryFilesAsync(
        DateTimeOffset olderThanUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int deleted = 0, failed = 0;
        long deletedBytes = 0;
        foreach (string path in Directory.EnumerateFiles(_root, ".*.tmp", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = Path.GetFileName(path);
            if (!IsManagedTemporaryFileName(name))
                continue;

            try
            {
                FileInfo info = new(path);
                if (!info.Exists || info.LastWriteTimeUtc > olderThanUtc.UtcDateTime
                    || (info.Attributes & FileAttributes.Directory) != 0)
                    continue;

                long length;
                // Exclusive access prevents cleanup from removing an upload still holding its temp file.
                using (FileStream probe = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    length = probe.Length;

                File.Delete(path);
                deleted++;
                deletedBytes = checked(deletedBytes + length);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { failed++; }
            catch (UnauthorizedAccessException) { failed++; }
        }

        return Task.FromResult(new TemporaryMediaCleanupResult(deleted, deletedBytes, failed));
    }

    private static bool IsManagedTemporaryFileName(string name)
        => name.Length == 37 && name[0] == '.' && name.EndsWith(".tmp", StringComparison.Ordinal)
            && Guid.TryParseExact(name.Substring(1, 32), "N", out _);

    private static bool TryGetStorageKey(string fileName, out string storageKey)
    {
        storageKey = null;
        int separator = fileName.LastIndexOf('.');
        if (separator != 32 || !Guid.TryParseExact(fileName.Substring(0, separator), "N", out _))
            return false;
        string extension = fileName.Substring(separator);
        if (Array.IndexOf(Extensions, extension) < 0)
            return false;
        storageKey = "media/" + fileName;
        return true;
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = ResolvePath(storageKey);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    private static bool ExistingFileMatches(string path, long expectedLength, string expectedSha256)
    {
        using FileStream existing = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
        if (existing.Length != expectedLength) return false;
        string existingHash = Convert.ToHexString(SHA256.HashData(existing)).ToLowerInvariant();
        return string.Equals(existingHash, expectedSha256, StringComparison.Ordinal);
    }

    private string ResolvePath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey) || !storageKey.StartsWith("media/", StringComparison.Ordinal)
            || storageKey.Length < 6 + 32 + 4 || storageKey.Length > 6 + 32 + 5)
            throw new ProductionMediaStorageException("media.storage_key.invalid", "The media storage key is invalid.");
        string id = storageKey.Substring(6, 32);
        string extension = storageKey.Substring(38);
        if (!Guid.TryParseExact(id, "N", out _) || Array.IndexOf(Extensions, extension) < 0)
            throw new ProductionMediaStorageException("media.storage_key.invalid", "The media storage key is invalid.");
        string path = Path.GetFullPath(Path.Combine(_root, id + extension));
        string rootPrefix = _root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(rootPrefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new ProductionMediaStorageException("media.storage_key.invalid", "The media storage key escapes the managed media directory.");
        return path;
    }

    internal static string SanitizeFileName(string value)
    {
        string name = Path.GetFileName((value ?? "").Replace('\\', '/')).Trim();
        foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
        name = name.Replace('/', '_').Replace('\\', '_');
        if (string.IsNullOrWhiteSpace(name)) name = "upload";
        return name.Length <= 120 ? name : name.Substring(name.Length - 120);
    }

    internal static (string MediaType, string Extension) DetectMedia(byte[] bytes, int length)
    {
        bool Starts(byte[] signature) => length >= signature.Length && bytes.AsSpan(0, signature.Length).SequenceEqual(signature);
        if (Starts([137, 80, 78, 71, 13, 10, 26, 10])) return ("image/png", ".png");
        if (Starts([255, 216, 255])) return ("image/jpeg", ".jpg");
        if (length >= 6 && (System.Text.Encoding.ASCII.GetString(bytes, 0, 6) is "GIF87a" or "GIF89a")) return ("image/gif", ".gif");
        if (length >= 12 && System.Text.Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP") return ("image/webp", ".webp");
        if (length >= 12 && System.Text.Encoding.ASCII.GetString(bytes, 4, 4) == "ftyp") return ("video/mp4", ".mp4");
        if (Starts([0x1A, 0x45, 0xDF, 0xA3])) return ("video/webm", ".webm");
        if (length >= 12 && System.Text.Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(bytes, 8, 4) == "WAVE") return ("audio/wav", ".wav");
        if (length >= 3 && System.Text.Encoding.ASCII.GetString(bytes, 0, 3) == "ID3") return ("audio/mpeg", ".mp3");
        if (length >= 2 && bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0) return ("audio/mpeg", ".mp3");
        throw new ProductionMediaStorageException("media.file.unsupported", "Only PNG, JPEG, GIF, WebP, MP4, WebM, WAV and MP3 media are supported.");
    }
}
