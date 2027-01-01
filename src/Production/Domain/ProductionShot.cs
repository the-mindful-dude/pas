using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Studio.Production.Domain;

/// <summary>Reference from a shot to a reusable, project-owned asset.</summary>
public sealed record ShotAssetLink(AssetId AssetId, ShotAssetUsage Usage, int Order);

/// <summary>A single visual or audio unit within a scene.</summary>
public sealed class ProductionShot
{
    private readonly List<ShotAssetLink> _assets = [];
    private readonly ReadOnlyCollection<ShotAssetLink> _assetView;

    public ShotId Id { get; }
    public ProjectId ProjectId { get; }
    public SceneId SceneId { get; }
    public string Name { get; private set; }
    public string CreativeBrief { get; private set; }
    public string Prompt { get; private set; }
    public string NegativePrompt { get; private set; }
    public int? DurationMilliseconds { get; private set; }
    public int Order { get; internal set; }
    public ShotStatus Status { get; private set; }
    public ShotStatus? StatusBeforeProjectArchive { get; private set; }
    public IReadOnlyList<ShotAssetLink> Assets => _assetView;

    internal ProductionShot(ShotId id, ProjectId projectId, SceneId sceneId, string name, int order)
    {
        if (id.IsEmpty || projectId.IsEmpty || sceneId.IsEmpty)
            throw new ProductionDomainException("shot.identity.invalid", "A shot requires valid project, scene and shot IDs.");
        Id = id;
        ProjectId = projectId;
        SceneId = sceneId;
        Name = RequireText(name, "shot.name.empty", "A shot name is required.");
        Order = order;
        Status = ShotStatus.Planned;
        _assetView = _assets.AsReadOnly();
    }

    internal void Rename(string name)
    {
        EnsureEditable();
        Name = RequireText(name, "shot.name.empty", "A shot name is required.");
    }

    internal void UpdateCreativeBrief(string brief)
    {
        EnsureEditable();
        CreativeBrief = brief?.Trim() ?? "";
    }

    internal void SetPrompts(string prompt, string negativePrompt)
    {
        EnsureEditable();
        Prompt = prompt?.Trim() ?? "";
        NegativePrompt = negativePrompt?.Trim() ?? "";
    }

    internal void SetDuration(int? durationMilliseconds)
    {
        EnsureEditable();
        if (durationMilliseconds is < 1 or > 3_600_000)
            throw new ProductionDomainException("shot.duration.invalid", "Shot duration must be between 1 ms and 1 hour, or omitted.");
        DurationMilliseconds = durationMilliseconds;
    }

    internal void MarkReady()
    {
        if (Status is not (ShotStatus.Planned or ShotStatus.Rejected))
            throw InvalidTransition("ready");
        Status = ShotStatus.Ready;
    }

    internal void MarkGenerating()
    {
        if (Status is not (ShotStatus.Ready or ShotStatus.Generated or ShotStatus.Approved))
            throw InvalidTransition("generating");
        Status = ShotStatus.Generating;
    }

    internal void MarkGenerated()
    {
        if (Status != ShotStatus.Generating)
            throw InvalidTransition("generated");
        Status = ShotStatus.Generated;
    }

    internal void Approve()
    {
        if (Status != ShotStatus.Generated)
            throw InvalidTransition("approved");
        Status = ShotStatus.Approved;
    }

    internal void Reject()
    {
        if (Status is not (ShotStatus.Generated or ShotStatus.Approved))
            throw InvalidTransition("rejected");
        Status = ShotStatus.Rejected;
    }

    internal void Archive()
    {
        if (Status == ShotStatus.Archived) return;
        Status = ShotStatus.Archived;
    }


    internal void RestoreLifecycleStatus(ShotStatus status)
    {
        if (!Enum.IsDefined(status))
            throw new ProductionDomainException("shot.status.invalid", "The stored shot lifecycle state is not supported.");
        Status = status;
    }

    internal void ArchiveByProject()
    {
        if (Status == ShotStatus.Archived) return;
        StatusBeforeProjectArchive = Status;
        Status = ShotStatus.Archived;
    }

    internal void RestoreFromProjectArchive()
    {
        if (!StatusBeforeProjectArchive.HasValue) return;
        Status = StatusBeforeProjectArchive.Value;
        StatusBeforeProjectArchive = null;
    }

    internal void AttachAsset(ProductionAsset asset, ShotAssetUsage usage)
    {
        EnsureEditable();
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.ProjectId != ProjectId)
            throw new ProductionDomainException("shot.asset.cross_project", "A shot can only reference assets owned by the same project.");
        if (_assets.Any(link => link.AssetId == asset.Id && link.Usage == usage))
            throw new ProductionDomainException("shot.asset.duplicate", "The asset is already attached to this shot for that usage.");
        _assets.Add(new(asset.Id, usage, _assets.Count));
    }

    internal void DetachAsset(AssetId assetId, ShotAssetUsage usage)
    {
        EnsureEditable();
        int index = _assets.FindIndex(link => link.AssetId == assetId && link.Usage == usage);
        if (index < 0) return;
        _assets.RemoveAt(index);
        NormalizeAssetOrder();
    }

    internal void MoveAsset(AssetId assetId, ShotAssetUsage usage, int newOrder)
    {
        EnsureEditable();
        int current = _assets.FindIndex(link => link.AssetId == assetId && link.Usage == usage);
        if (current < 0) throw new ProductionDomainException("shot.asset.not_found", "The asset link does not exist on this shot.");
        if (newOrder < 0 || newOrder >= _assets.Count)
            throw new ProductionDomainException("shot.asset.order.invalid", "Asset order must be within the current shot asset range.");
        ShotAssetLink item = _assets[current];
        _assets.RemoveAt(current);
        _assets.Insert(newOrder, item);
        NormalizeAssetOrder();
    }

    internal static string RequireText(string value, string code, string message)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ProductionDomainException(code, message);
        return value.Trim();
    }

    private void EnsureEditable()
    {
        if (Status == ShotStatus.Archived)
            throw new ProductionDomainException("shot.archived", "An archived shot cannot be modified.");
    }

    private ProductionDomainException InvalidTransition(string target)
        => new("shot.transition.invalid", $"A shot in state '{Status}' cannot transition to '{target}'.");

    private void NormalizeAssetOrder()
    {
        for (int i = 0; i < _assets.Count; i++)
            _assets[i] = _assets[i] with { Order = i };
    }
}
