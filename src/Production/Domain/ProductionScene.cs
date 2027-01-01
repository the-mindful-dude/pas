using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Studio.Production.Domain;

/// <summary>A narrative or structural unit that owns an ordered collection of shots.</summary>
public sealed class ProductionScene
{
    private readonly List<ProductionShot> _shots = [];
    private readonly ReadOnlyCollection<ProductionShot> _shotView;

    public SceneId Id { get; }
    public ProjectId ProjectId { get; }
    public string Name { get; private set; }
    public string Description { get; private set; }
    public int Order { get; internal set; }
    public SceneStatus Status { get; private set; }
    public SceneStatus? StatusBeforeProjectArchive { get; private set; }
    public IReadOnlyList<ProductionShot> Shots => _shotView;

    internal ProductionScene(SceneId id, ProjectId projectId, string name, int order)
    {
        if (id.IsEmpty || projectId.IsEmpty)
            throw new ProductionDomainException("scene.identity.invalid", "A scene requires valid project and scene IDs.");
        Id = id;
        ProjectId = projectId;
        Name = ProductionShot.RequireText(name, "scene.name.empty", "A scene name is required.");
        Order = order;
        Status = SceneStatus.Planned;
        _shotView = _shots.AsReadOnly();
    }

    internal void Rename(string name)
    {
        EnsureEditable();
        Name = ProductionShot.RequireText(name, "scene.name.empty", "A scene name is required.");
    }

    internal void UpdateDescription(string description)
    {
        EnsureEditable();
        Description = description?.Trim() ?? "";
    }

    internal ProductionShot AddShot(string name)
    {
        EnsureEditable();
        ProductionShot shot = new(ShotId.New(), ProjectId, Id, name, _shots.Count);
        _shots.Add(shot);
        return shot;
    }

    internal ProductionShot RestoreShot(ShotId shotId, string name, int order)
    {
        EnsureEditable();
        if (shotId.IsEmpty || _shots.Any(shot => shot.Id == shotId) || order != _shots.Count)
            throw new ProductionDomainException("scene.shot.identity.invalid", "A restored shot ID must be unique and its order contiguous within the scene.");
        ProductionShot shot = new(shotId, ProjectId, Id, name, order);
        _shots.Add(shot);
        return shot;
    }

    internal void MoveShot(ShotId shotId, int newOrder)
    {
        EnsureEditable();
        int current = _shots.FindIndex(shot => shot.Id == shotId);
        if (current < 0) throw new ProductionDomainException("scene.shot.not_found", "The shot does not belong to this scene.");
        if (newOrder < 0 || newOrder >= _shots.Count)
            throw new ProductionDomainException("scene.shot.order.invalid", "Shot order must be within the current scene range.");
        ProductionShot shot = _shots[current];
        if (shot.Status == ShotStatus.Archived)
            throw new ProductionDomainException("shot.archived", "An archived shot cannot be reordered.");
        _shots.RemoveAt(current);
        _shots.Insert(newOrder, shot);
        NormalizeShotOrder();
    }

    internal void MarkInProgress()
    {
        EnsureEditable();
        if (Status == SceneStatus.Complete)
            throw new ProductionDomainException("scene.transition.invalid", "A completed scene cannot return to in-progress.");
        Status = SceneStatus.InProgress;
    }

    internal void MarkComplete()
    {
        EnsureEditable();
        if (_shots.Count == 0)
            throw new ProductionDomainException("scene.empty", "A scene needs at least one shot before it can be completed.");
        if (_shots.Any(shot => shot.Status is not (ShotStatus.Generated or ShotStatus.Approved or ShotStatus.Archived)))
            throw new ProductionDomainException("scene.shots.incomplete", "Every non-archived shot must be generated or approved before completing the scene.");
        Status = SceneStatus.Complete;
    }

    internal void Archive()
    {
        if (Status == SceneStatus.Archived) return;
        Status = SceneStatus.Archived;
        foreach (ProductionShot shot in _shots) shot.Archive();
    }


    internal void RestoreLifecycleStatus(SceneStatus status)
    {
        if (!Enum.IsDefined(status))
            throw new ProductionDomainException("scene.status.invalid", "The stored scene lifecycle state is not supported.");
        Status = status;
    }

    internal void ArchiveByProject()
    {
        if (Status == SceneStatus.Archived) return;
        StatusBeforeProjectArchive = Status;
        Status = SceneStatus.Archived;
        foreach (ProductionShot shot in _shots) shot.ArchiveByProject();
    }

    internal void RestoreFromProjectArchive()
    {
        foreach (ProductionShot shot in _shots) shot.RestoreFromProjectArchive();
        if (!StatusBeforeProjectArchive.HasValue) return;
        Status = StatusBeforeProjectArchive.Value;
        StatusBeforeProjectArchive = null;
    }

    internal bool ContainsShot(ShotId shotId) => _shots.Any(shot => shot.Id == shotId);

    private void EnsureEditable()
    {
        if (Status == SceneStatus.Archived)
            throw new ProductionDomainException("scene.archived", "An archived scene cannot be modified.");
    }

    private void NormalizeShotOrder()
    {
        for (int i = 0; i < _shots.Count; i++)
            _shots[i].Order = i;
    }
}
