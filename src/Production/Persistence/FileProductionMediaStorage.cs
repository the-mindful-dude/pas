using System;
using System.Buffers;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Application;

namespace Studio.Production.Persistence;

/// <summary>
/// Local media store. It accepts only recognized media signatures, writes to a same-volume
/// temporary file, and atomically renames only after size and SHA-256 validation complete.
/// </summary>
public sealed class FileProductionMediaStorage : IProductionMediaStorage
{
    public const long MaximumFileLength = 256L * 1024 * 1024;
    private readonly string _root;
    private static readonly string[] Extensions = [".png", ".jpg", ".gif", ".webp", ".mp4", ".webm", ".wav", ".mp3"];

    public FileProductionMediaStorage(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("An application data directory is required.", nameof(dataDirectory));
        _root = Path.Combine(Path.GetFullPath(dataDirectory), "Production", "Media");
        Directory.CreateDirectory(_root);
    }

    public async Task<StoredProductionMedia> StoreAsync(Stream source, string originalFileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead) throw new ProductionMediaStorageException("media.stream.unreadable", "The supplied media stream cannot be read.");
        string safeName = SanitizeFileName(originalFileName);
        string id = Guid.NewGuid().ToString("N");
        string temporaryPath = Path.Combine(_root, "." + id + ".tmp");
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
                    int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                    if (read == 0) break;
                    length = checked(length + read);
                    if (length > MaximumFileLength)
                        throw new ProductionMediaStorageException("media.file.too_large", $"Media files cannot exceed {MaximumFileLength} bytes.");
                    if (prefixLength < prefix.Length)
                    {
                        int take = Math.Min(prefix.Length - prefixLength, read);
                        Buffer.BlockCopy(buffer, 0, prefix, prefixLength, take);
                        prefixLength += take;
                    }
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
                if (length == 0) throw new ProductionMediaStorageException("media.file.empty", "The uploaded media file is empty.");
                (string mediaType, string extension) = DetectMedia(prefix, prefixLength);
                await output.FlushAsync(cancellationToken);
                storageKey = "media/" + id + extension;
                string finalPath = ResolvePath(storageKey);
                output.Close();
                File.Move(temporaryPath, finalPath, overwrite: false);
                string digest = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                string normalizedName = Path.GetFileNameWithoutExtension(safeName) + extension;
                return new StoredProductionMedia(storageKey, normalizedName, mediaType, digest, length);
            }
        }
        catch
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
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

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = ResolvePath(storageKey);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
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

public sealed class ProductionMediaStorageException(string code, string message, Exception innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = string.IsNullOrWhiteSpace(code)
        ? throw new ArgumentException("A media storage error code is required.", nameof(code))
        : code;
}
