using System;

namespace Studio.Production.Domain;

/// <summary>A project-owned media asset. StorageKey is opaque and interpreted only by a storage adapter.</summary>
public sealed class ProductionAsset
{
    public AssetId Id { get; }
    public ProjectId ProjectId { get; }
    public AssetMediaKind MediaKind { get; }
    public AssetOrigin Origin { get; }
    public string StorageKey { get; }
    public string FileName { get; }
    public string MediaType { get; }
    public string Sha256 { get; }
    public DateTimeOffset CreatedUtc { get; }
    public GenerationJobId? SourceGenerationJobId { get; }

    public ProductionAsset(
        AssetId id,
        ProjectId projectId,
        AssetMediaKind mediaKind,
        AssetOrigin origin,
        string storageKey,
        DateTimeOffset createdUtc,
        string fileName = "",
        string mediaType = "",
        string sha256 = "",
        GenerationJobId? sourceGenerationJobId = null)
    {
        if (id.IsEmpty) throw new ProductionDomainException("asset.id.empty", "An asset requires a non-empty ID.");
        if (projectId.IsEmpty) throw new ProductionDomainException("asset.project.empty", "An asset must belong to a project.");
        if (string.IsNullOrWhiteSpace(storageKey)) throw new ProductionDomainException("asset.storage_key.empty", "An asset requires an opaque storage key.");
        if (!string.IsNullOrWhiteSpace(sha256) && (sha256.Length != 64 || !IsHex(sha256)))
            throw new ProductionDomainException("asset.hash.invalid", "An asset SHA-256 hash must contain exactly 64 hexadecimal characters.");

        Id = id;
        ProjectId = projectId;
        MediaKind = mediaKind;
        Origin = origin;
        StorageKey = storageKey.Trim();
        CreatedUtc = createdUtc;
        FileName = fileName?.Trim() ?? "";
        MediaType = mediaType?.Trim() ?? "";
        Sha256 = sha256?.ToLowerInvariant() ?? "";
        if (sourceGenerationJobId.HasValue && sourceGenerationJobId.Value.IsEmpty)
            throw new ProductionDomainException("asset.generation_job.invalid", "A generated asset source job ID must be valid.");
        SourceGenerationJobId = sourceGenerationJobId;
    }

    private static bool IsHex(string value)
    {
        foreach (char character in value)
        {
            if (!Uri.IsHexDigit(character)) return false;
        }
        return true;
    }
}
