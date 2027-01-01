using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Application;
using Studio.Production.Domain;

namespace Studio.Production.Persistence;

/// <summary>
/// Portable, versioned production archive. The manifest contains the complete aggregate;
/// media binaries are separate ZIP entries and are revalidated by the media storage adapter on import.
/// </summary>
public sealed class ProductionArchiveService(
    IProductionProjectRepository projects,
    IProductionMediaStorage mediaStorage)
{
    public const int CurrentFormatVersion = 1;
    public const long MaximumArchiveLength = 2L * 1024 * 1024 * 1024;
    private const long MaximumManifestLength = 16L * 1024 * 1024;
    private const string ManifestEntryName = "manifest.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly IProductionProjectRepository _projects = projects ?? throw new ArgumentNullException(nameof(projects));
    private readonly IProductionMediaStorage _mediaStorage = mediaStorage ?? throw new ArgumentNullException(nameof(mediaStorage));

    public async Task ExportAsync(ProjectId projectId, Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite) throw new ArgumentException("The archive destination must be writable.", nameof(destination));
        ProductionProjectRecord record = await _projects.GetVersionedAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
        if (record.Project.Assets.Count > 10_000)
            throw new ProductionArchiveException("archive.asset_count.invalid", "The project contains too many assets for one portable archive.");

        ProductionProjectDocument document = ProductionProjectDocumentMapper.FromDomain(record.Project, record.Version);
        ValidateDocument(document);
        foreach (ProductionAssetDocument asset in document.Assets)
            asset.StorageKey = "media/" + asset.Id + ".bin";

        using ZipArchive archive = new(destination, ZipArchiveMode.Create, leaveOpen: true);
        long totalMediaLength = 0;
        foreach (ProductionAsset asset in record.Project.Assets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ZipArchiveEntry mediaEntry = archive.CreateEntry("media/" + asset.Id + ".bin", CompressionLevel.NoCompression);
            await using Stream source = await _mediaStorage.OpenReadAsync(asset.StorageKey, cancellationToken);
            await using Stream target = mediaEntry.Open();
            ProductionAssetDocument archiveAsset = document.Assets.First(item => item.Id == asset.Id.ToString());
            totalMediaLength = checked(totalMediaLength + await CopyAndVerifyMediaAsync(source, target, asset, archiveAsset, cancellationToken));
            if (totalMediaLength > MaximumArchiveLength - MaximumManifestLength)
                throw new ProductionArchiveException("archive.size.invalid", "The production media exceeds the supported total archive size.");
        }

        ProjectArchiveManifest manifest = new()
        {
            FormatVersion = CurrentFormatVersion,
            ExportedUtc = DateTimeOffset.UtcNow,
            Project = document
        };
        using MemoryStream manifestBuffer = new();
        await JsonSerializer.SerializeAsync(manifestBuffer, manifest, JsonOptions, cancellationToken);
        if (manifestBuffer.Length > MaximumManifestLength)
            throw new ProductionArchiveException("archive.manifest.too_large", "The project metadata exceeds the supported portable manifest size.");
        ZipArchiveEntry manifestEntry = archive.CreateEntry(ManifestEntryName, CompressionLevel.Fastest);
        manifestBuffer.Position = 0;
        await using (Stream manifestStream = manifestEntry.Open())
            await manifestBuffer.CopyToAsync(manifestStream, 81920, cancellationToken);
    }

    public async Task<ProductionProjectRecord> ImportAsync(Stream source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead || !source.CanSeek)
            throw new ArgumentException("The archive source must be readable and seekable.", nameof(source));
        if (source.Length > MaximumArchiveLength)
            throw new ProductionArchiveException("archive.size.invalid", "The production archive exceeds the supported upload size.");

        Dictionary<string, ZipArchiveEntry> entries = new(StringComparer.Ordinal);
        List<string> newlyStoredKeys = [];
        try
        {
            using ZipArchive archive = new(source, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count is < 1 or > 10_001)
                throw new ProductionArchiveException("archive.entries.invalid", "The production archive contains an invalid number of entries.");
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Name) || entry.FullName.StartsWith("/", StringComparison.Ordinal)
                    || entry.FullName.Contains('\\') || entry.FullName.Split('/').Any(segment => segment is "." or ".."))
                    throw new ProductionArchiveException("archive.entry_path.invalid", "The production archive contains an unsafe entry path.");
                if (!entries.TryAdd(entry.FullName, entry))
                    throw new ProductionArchiveException("archive.entry_duplicate", "The production archive contains duplicate entry names.");
            }

            if (!entries.TryGetValue(ManifestEntryName, out ZipArchiveEntry manifestEntry)
                || manifestEntry.Length <= 0 || manifestEntry.Length > MaximumManifestLength)
                throw new ProductionArchiveException("archive.manifest.invalid", "The production archive manifest is missing or exceeds the supported size.");

            ProjectArchiveManifest manifest;
            try
            {
                await using Stream manifestStream = manifestEntry.Open();
                manifest = await JsonSerializer.DeserializeAsync<ProjectArchiveManifest>(manifestStream, JsonOptions, cancellationToken)
                    ?? throw new ProductionArchiveException("archive.manifest.invalid", "The production archive manifest is empty or invalid.");
            }
            catch (JsonException exception)
            {
                throw new ProductionArchiveException("archive.manifest.invalid", "The production archive manifest is not valid JSON.", exception);
            }

            if (manifest.FormatVersion != CurrentFormatVersion)
                throw new ProductionArchiveException("archive.version.unsupported", $"Production archive version {manifest.FormatVersion} is not supported.");
            ProductionProjectDocument document = manifest.Project
                ?? throw new ProductionArchiveException("archive.project.missing", "The production archive does not contain a project aggregate.");
            if (!Guid.TryParse(document.Id, out _))
                throw new ProductionArchiveException("archive.project.identity.invalid", "The production archive contains an invalid project ID.");
            document.Assets ??= [];
            document.Scenes ??= [];
            document.GenerationJobs ??= [];
            ValidateDocument(document);
            if (document.Assets.Count > 10_000 || entries.Count != document.Assets.Count + 1)
                throw new ProductionArchiveException("archive.asset_manifest.invalid", "The archive entries do not match the asset manifest.");

            if (await _projects.GetAsync(new ProjectId(Guid.Parse(document.Id)), cancellationToken) is not null)
                throw new ProductionApplicationException("project.duplicate", "A project with this ID already exists. Import was cancelled without replacing it.");

            long totalMediaLength = 0;
            HashSet<string> expectedEntries = new(StringComparer.Ordinal) { ManifestEntryName };
            foreach (ProductionAssetDocument asset in document.Assets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Guid.TryParse(asset.Id, out _)
                    || (!string.IsNullOrWhiteSpace(asset.Sha256) && (asset.Sha256.Length != 64 || asset.Sha256.Any(character => !Uri.IsHexDigit(character)))))
                    throw new ProductionArchiveException("archive.asset_metadata.invalid", "An asset in the archive has invalid identity or integrity metadata.");
                string entryName = "media/" + asset.Id + ".bin";
                if (!expectedEntries.Add(entryName) || !entries.TryGetValue(entryName, out ZipArchiveEntry mediaEntry))
                    throw new ProductionArchiveException("archive.asset_missing", "A media file referenced by the manifest is missing.");
                if (mediaEntry.Length <= 0 || mediaEntry.Length > IProductionMediaStorage.MaximumFileLength)
                    throw new ProductionArchiveException("archive.asset_size.invalid", "An archived media file is empty or exceeds the per-file size limit.");
                totalMediaLength = checked(totalMediaLength + mediaEntry.Length);
                if (totalMediaLength > MaximumArchiveLength)
                    throw new ProductionArchiveException("archive.size.invalid", "The uncompressed production archive exceeds the supported total size.");

                StoredProductionMedia stored;
                await using (Stream mediaStream = mediaEntry.Open())
                    stored = await _mediaStorage.StoreAsync(mediaStream, asset.FileName, cancellationToken);
                newlyStoredKeys.Add(stored.StorageKey);
                AssetMediaKind detectedKind = stored.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ? AssetMediaKind.Image
                    : stored.MediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ? AssetMediaKind.Video : AssetMediaKind.Audio;
                if (stored.Length != mediaEntry.Length || detectedKind != (AssetMediaKind)asset.MediaKind
                    || (!string.IsNullOrWhiteSpace(asset.Sha256) && !string.Equals(stored.Sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(asset.MediaType) && !string.Equals(stored.MediaType, asset.MediaType, StringComparison.OrdinalIgnoreCase)))
                    throw new ProductionArchiveException("archive.asset_integrity_failed", $"Media integrity validation failed for '{asset.FileName}'.");
                asset.StorageKey = stored.StorageKey;
                asset.FileName = stored.FileName;
                asset.MediaType = stored.MediaType;
                asset.Sha256 = stored.Sha256;
            }

            if (expectedEntries.Count != entries.Count)
                throw new ProductionArchiveException("archive.unexpected_entry", "The production archive contains files not declared by its manifest.");

            ProductionProject project;
            try
            {
                project = ProductionProjectDocumentMapper.ToDomain(document);
            }
            catch (Exception exception) when (exception is ProductionDomainException or FormatException or ArgumentException or InvalidOperationException)
            {
                throw new ProductionArchiveException("archive.project.invalid", "The production archive contains a project aggregate that violates production data invariants.", exception);
            }

            await _projects.AddAsync(project, cancellationToken);
            newlyStoredKeys.Clear();
            return new ProductionProjectRecord(project, 1);
        }
        catch (Exception importException)
        {
            List<Exception> cleanupFailures = [];
            foreach (string storageKey in newlyStoredKeys)
            {
                try { await _mediaStorage.DeleteAsync(storageKey, CancellationToken.None); }
                catch (Exception cleanupException) { cleanupFailures.Add(cleanupException); }
            }
            if (cleanupFailures.Count > 0)
            {
                cleanupFailures.Insert(0, importException);
                throw new ProductionArchiveException("archive.rollback.failed",
                    "Production import failed and one or more newly stored media files could not be removed.",
                    new AggregateException(cleanupFailures));
            }
            throw;
        }
    }

    private static async Task<long> CopyAndVerifyMediaAsync(
        Stream source, Stream destination, ProductionAsset asset, ProductionAssetDocument archiveAsset,
        CancellationToken cancellationToken)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        byte[] prefix = new byte[16];
        int prefixLength = 0;
        long length = 0;
        while (true)
        {
            int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (read == 0) break;
            length = checked(length + read);
            if (length > IProductionMediaStorage.MaximumFileLength)
                throw new ProductionArchiveException("archive.asset_size.invalid", $"Asset '{asset.FileName}' exceeds the supported media size.");
            if (prefixLength < prefix.Length)
            {
                int take = Math.Min(prefix.Length - prefixLength, read);
                Buffer.BlockCopy(buffer, 0, prefix, prefixLength, take);
                prefixLength += take;
            }
            hash.AppendData(buffer, 0, read);
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
        if (length == 0)
            throw new ProductionArchiveException("archive.asset_integrity_failed", $"Stored media is empty for '{asset.FileName}'.");
        (string detectedMediaType, string detectedExtension) = FileProductionMediaStorage.DetectMedia(prefix, prefixLength);
        AssetMediaKind detectedKind = detectedMediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ? AssetMediaKind.Image
            : detectedMediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ? AssetMediaKind.Video : AssetMediaKind.Audio;
        string digest = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        if (detectedKind != asset.MediaKind
            || (!string.IsNullOrWhiteSpace(asset.Sha256) && !string.Equals(digest, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(asset.MediaType) && !string.Equals(detectedMediaType, asset.MediaType, StringComparison.OrdinalIgnoreCase)))
            throw new ProductionArchiveException("archive.asset_integrity_failed", $"Stored media integrity validation failed for '{asset.FileName}'.");
        archiveAsset.Sha256 = digest;
        archiveAsset.MediaType = detectedMediaType;
        string safeName = FileProductionMediaStorage.SanitizeFileName(archiveAsset.FileName);
        archiveAsset.FileName = Path.GetFileNameWithoutExtension(safeName) + detectedExtension;
        return length;
    }

    private static void ValidateDocument(ProductionProjectDocument document)
    {
        if (string.IsNullOrWhiteSpace(document.Name) || !Enum.IsDefined(typeof(ProjectStatus), document.Status)
            || (document.StatusBeforeArchive.HasValue && !Enum.IsDefined(typeof(ProjectStatus), document.StatusBeforeArchive.Value)))
            throw new ProductionArchiveException("archive.project.invalid", "The project metadata or lifecycle state is invalid.");
        if (document.Scenes.Count > 10_000 || document.GenerationJobs.Count > 100_000)
            throw new ProductionArchiveException("archive.project.size.invalid", "The project contains too many production records.");
        int shotCount = 0;
        foreach (ProductionSceneDocument scene in document.Scenes)
        {
            if (scene is null || !Guid.TryParse(scene.Id, out _) || !Enum.IsDefined(typeof(SceneStatus), scene.Status)
                || (scene.StatusBeforeProjectArchive.HasValue && !Enum.IsDefined(typeof(SceneStatus), scene.StatusBeforeProjectArchive.Value)))
                throw new ProductionArchiveException("archive.scene.invalid", "A scene has invalid identity or lifecycle metadata.");
            scene.Shots ??= [];
            shotCount = checked(shotCount + scene.Shots.Count);
            if (shotCount > 100_000)
                throw new ProductionArchiveException("archive.project.size.invalid", "The project contains too many shots.");
            foreach (ProductionShotDocument shot in scene.Shots)
            {
                if (shot is null || !Guid.TryParse(shot.Id, out _) || !Enum.IsDefined(typeof(ShotStatus), shot.Status)
                    || (shot.StatusBeforeProjectArchive.HasValue && !Enum.IsDefined(typeof(ShotStatus), shot.StatusBeforeProjectArchive.Value)))
                    throw new ProductionArchiveException("archive.shot.invalid", "A shot has invalid identity or lifecycle metadata.");
                foreach (ProductionShotAssetDocument link in shot.Assets ?? [])
                {
                    if (link is null || !Guid.TryParse(link.AssetId, out _) || !Enum.IsDefined(typeof(ShotAssetUsage), link.Usage))
                        throw new ProductionArchiveException("archive.asset_link.invalid", "A shot contains an invalid asset association.");
                }
            }
        }
        foreach (ProductionAssetDocument asset in document.Assets)
        {
            if (asset is null || !Enum.IsDefined(typeof(AssetMediaKind), asset.MediaKind)
                || !Enum.IsDefined(typeof(AssetOrigin), asset.Origin))
                throw new ProductionArchiveException("archive.asset_metadata.invalid", "An asset has an unsupported media kind or origin.");
        }
        foreach (ProductionGenerationJobDocument job in document.GenerationJobs)
        {
            if (job is null || !Guid.TryParse(job.Id, out _) || !Enum.IsDefined(typeof(GenerationJobStatus), job.Status))
                throw new ProductionArchiveException("archive.generation.invalid", "A generation job has invalid identity or lifecycle metadata.");
            HashSet<string> settingKeys = new(StringComparer.Ordinal);
            foreach (ProductionSettingDocument setting in job.Settings ?? [])
            {
                if (setting is null || string.IsNullOrWhiteSpace(setting.Key) || !settingKeys.Add(setting.Key))
                    throw new ProductionArchiveException("archive.generation.settings.invalid", "A generation job contains invalid or duplicate setting keys.");
            }
            foreach (string outputId in job.OutputAssetIds ?? [])
            {
                if (!Guid.TryParse(outputId, out _))
                    throw new ProductionArchiveException("archive.generation.output.invalid", "A generation job contains an invalid output asset ID.");
            }
        }
    }
}

public sealed class ProjectArchiveManifest
{
    public int FormatVersion { get; set; }
    public DateTimeOffset ExportedUtc { get; set; }
    public ProductionProjectDocument Project { get; set; }
}

public sealed class ProductionArchiveException(string code, string message, Exception innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = string.IsNullOrWhiteSpace(code)
        ? throw new ArgumentException("An archive error code is required.", nameof(code))
        : code;
}
