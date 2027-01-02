using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Studio.Production.Domain;

/// <summary>Aggregate root for a project and all project-owned production records.</summary>
public sealed class ProductionProject
{
    private readonly List<ProductionScene> _scenes = [];
    private readonly List<ProductionAsset> _assets = [];
    private readonly List<ProductionGenerationJob> _generationJobs = [];
    private readonly ReadOnlyCollection<ProductionScene> _sceneView;
    private readonly ReadOnlyCollection<ProductionAsset> _assetView;
    private readonly ReadOnlyCollection<ProductionGenerationJob> _jobView;

    public ProjectId Id { get; }
    public string Name { get; private set; }
    public string Description { get; private set; }
    public ProjectStatus Status { get; private set; }
    public ProjectStatus? StatusBeforeArchive { get; private set; }
    public bool CanRestore => Status == ProjectStatus.Archived && StatusBeforeArchive.HasValue;
    public DateTimeOffset CreatedUtc { get; }
    public DateTimeOffset UpdatedUtc { get; private set; }
    public IReadOnlyList<ProductionScene> Scenes => _sceneView;
    public IReadOnlyList<ProductionAsset> Assets => _assetView;
    public IReadOnlyList<ProductionGenerationJob> GenerationJobs => _jobView;

    public ProductionProject(ProjectId id, string name, DateTimeOffset createdUtc, string description = "")
    {
        if (id.IsEmpty) throw new ProductionDomainException("project.id.empty", "A project requires a non-empty ID.");
        Id = id;
        Name = ProductionShot.RequireText(name, "project.name.empty", "A project name is required.");
        Description = description?.Trim() ?? "";
        CreatedUtc = createdUtc;
        UpdatedUtc = createdUtc;
        Status = ProjectStatus.Draft;
        _sceneView = _scenes.AsReadOnly();
        _assetView = _assets.AsReadOnly();
        _jobView = _generationJobs.AsReadOnly();
    }

    public void Rename(string name, DateTimeOffset now)
    {
        EnsureEditable();
        Name = ProductionShot.RequireText(name, "project.name.empty", "A project name is required.");
        UpdatedUtc = now;
    }

    public void UpdateDescription(string description, DateTimeOffset now)
    {
        EnsureEditable();
        Description = description?.Trim() ?? "";
        UpdatedUtc = now;
    }

    public void Activate(DateTimeOffset now)
    {
        if (Status == ProjectStatus.Archived)
            throw new ProductionDomainException("project.archived", "An archived project cannot be activated.");
        Status = ProjectStatus.Active;
        UpdatedUtc = now;
    }

    public void Archive(DateTimeOffset now)
    {
        if (Status == ProjectStatus.Archived) return;
        if (_generationJobs.Any(job => job.Status is GenerationJobStatus.Queued or GenerationJobStatus.Running))
            throw new ProductionDomainException("project.generation.active", "Cancel or finish active generation jobs before archiving the project.");
        StatusBeforeArchive = Status;
        foreach (ProductionScene scene in _scenes) scene.ArchiveByProject();
        Status = ProjectStatus.Archived;
        UpdatedUtc = now;
    }


    /// <summary>Restores the exact lifecycle states captured by the project archive operation.</summary>
    public void Restore(DateTimeOffset now)
    {
        if (!CanRestore)
            throw new ProductionDomainException("project.restore.unavailable", "This archived project has no recoverable pre-archive lifecycle snapshot.");
        foreach (ProductionScene scene in _scenes) scene.RestoreFromProjectArchive();
        Status = StatusBeforeArchive.Value;
        StatusBeforeArchive = null;
        UpdatedUtc = now;
    }

    internal void RestoreLegacyArchived()
    {
        Status = ProjectStatus.Archived;
        StatusBeforeArchive = null;
    }

    public void RenameScene(SceneId sceneId, string name, DateTimeOffset now)
    {
        EnsureEditable();
        FindScene(sceneId).Rename(name);
        UpdatedUtc = now;
    }

    public void UpdateSceneDescription(SceneId sceneId, string description, DateTimeOffset now)
    {
        EnsureEditable();
        FindScene(sceneId).UpdateDescription(description);
        UpdatedUtc = now;
    }

    public void RenameShot(SceneId sceneId, ShotId shotId, string name, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).Rename(name);
        UpdatedUtc = now;
    }

    public ProductionScene AddScene(string name, DateTimeOffset now)
    {
        EnsureEditable();
        ProductionScene scene = new(SceneId.New(), Id, name, _scenes.Count);
        _scenes.Add(scene);
        UpdatedUtc = now;
        return scene;
    }

    internal ProductionScene RestoreScene(SceneId sceneId, string name, int order)
    {
        if (sceneId.IsEmpty || _scenes.Any(scene => scene.Id == sceneId) || order != _scenes.Count)
            throw new ProductionDomainException("project.scene.identity.invalid", "A restored scene ID must be unique and its order contiguous within the project.");
        ProductionScene scene = new(sceneId, Id, name, order);
        _scenes.Add(scene);
        return scene;
    }

    internal ProductionShot RestoreShot(SceneId sceneId, ShotId shotId, string name, int order)
        => FindScene(sceneId).RestoreShot(shotId, name, order);

    internal ProductionGenerationJob RestoreGenerationJob(
        GenerationJobId jobId,
        string engineKey,
        string prompt,
        string negativePrompt,
        IReadOnlyDictionary<string, string> settings,
        DateTimeOffset createdUtc,
        DateTimeOffset updatedUtc,
        SceneId? sceneId,
        ShotId? shotId)
    {
        if (jobId.IsEmpty || _generationJobs.Any(job => job.Id == jobId))
            throw new ProductionDomainException("project.generation.identity.invalid", "A restored generation job ID must be valid and unique within the project.");
        if (sceneId.HasValue) FindScene(sceneId.Value);
        if (shotId.HasValue)
        {
            if (!sceneId.HasValue) throw new ProductionDomainException("project.generation.scene.required", "A restored shot association requires a scene.");
            FindShot(sceneId.Value, shotId.Value);
        }
        ProductionGenerationJob job = new(jobId, Id, sceneId, shotId, engineKey, prompt, negativePrompt, settings, createdUtc);
        _generationJobs.Add(job);
        UpdatedUtc = updatedUtc;
        return job;
    }

    public ProductionShot AddShot(SceneId sceneId, string name, DateTimeOffset now)
    {
        EnsureEditable();
        ProductionShot shot = FindScene(sceneId).AddShot(name);
        UpdatedUtc = now;
        return shot;
    }

    public void MoveShot(SceneId sceneId, ShotId shotId, int newOrder, DateTimeOffset now)
    {
        EnsureEditable();
        FindScene(sceneId).MoveShot(shotId, newOrder);
        UpdatedUtc = now;
    }

    public void UpdateShotPrompts(SceneId sceneId, ShotId shotId, string prompt, string negativePrompt, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).SetPrompts(prompt, negativePrompt);
        UpdatedUtc = now;
    }

    public void UpdateShotBrief(SceneId sceneId, ShotId shotId, string brief, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).UpdateCreativeBrief(brief);
        UpdatedUtc = now;
    }

    public void SetShotDuration(SceneId sceneId, ShotId shotId, int? durationMilliseconds, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).SetDuration(durationMilliseconds);
        UpdatedUtc = now;
    }

    public void MarkShotReady(SceneId sceneId, ShotId shotId, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).MarkReady();
        UpdatedUtc = now;
    }

    public void MarkShotGenerating(SceneId sceneId, ShotId shotId, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).MarkGenerating();
        UpdatedUtc = now;
    }

    public void MarkShotGenerated(SceneId sceneId, ShotId shotId, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).MarkGenerated();
        UpdatedUtc = now;
    }

    public void ApproveShot(SceneId sceneId, ShotId shotId, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).Approve();
        UpdatedUtc = now;
    }

    public void RejectShot(SceneId sceneId, ShotId shotId, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).Reject();
        UpdatedUtc = now;
    }

    public void MarkSceneInProgress(SceneId sceneId, DateTimeOffset now)
    {
        EnsureEditable();
        FindScene(sceneId).MarkInProgress();
        UpdatedUtc = now;
    }

    public void MarkSceneComplete(SceneId sceneId, DateTimeOffset now)
    {
        EnsureEditable();
        FindScene(sceneId).MarkComplete();
        UpdatedUtc = now;
    }

    public void ArchiveScene(SceneId sceneId, DateTimeOffset now)
    {
        EnsureEditable();
        if (_generationJobs.Any(job => job.SceneId == sceneId && job.Status is GenerationJobStatus.Queued or GenerationJobStatus.Running))
            throw new ProductionDomainException("scene.generation.active", "Cancel or finish generation jobs for this scene before archiving it.");
        FindScene(sceneId).Archive();
        UpdatedUtc = now;
    }

    public void ArchiveShot(SceneId sceneId, ShotId shotId, DateTimeOffset now)
    {
        EnsureEditable();
        if (_generationJobs.Any(job => job.ShotId == shotId && job.Status is GenerationJobStatus.Queued or GenerationJobStatus.Running))
            throw new ProductionDomainException("shot.generation.active", "Cancel or finish generation jobs for this shot before archiving it.");
        FindShot(sceneId, shotId).Archive();
        UpdatedUtc = now;
    }

    public void MoveScene(SceneId sceneId, int newOrder, DateTimeOffset now)
    {
        EnsureEditable();
        int current = _scenes.FindIndex(scene => scene.Id == sceneId);
        if (current < 0) throw new ProductionDomainException("project.scene.not_found", "The scene does not belong to this project.");
        if (newOrder < 0 || newOrder >= _scenes.Count)
            throw new ProductionDomainException("project.scene.order.invalid", "Scene order must be within the current project range.");
        ProductionScene scene = _scenes[current];
        if (scene.Status == SceneStatus.Archived)
            throw new ProductionDomainException("scene.archived", "An archived scene cannot be reordered.");
        _scenes.RemoveAt(current);
        _scenes.Insert(newOrder, scene);
        for (int i = 0; i < _scenes.Count; i++) _scenes[i].Order = i;
        UpdatedUtc = now;
    }

    public void AttachAssetToShot(SceneId sceneId, ShotId shotId, AssetId assetId, ShotAssetUsage usage, DateTimeOffset now)
    {
        EnsureEditable();
        ProductionScene scene = FindScene(sceneId);
        ProductionShot shot = scene.Shots.FirstOrDefault(item => item.Id == shotId)
            ?? throw new ProductionDomainException("project.shot.not_found", "The shot does not belong to the selected project scene.");
        ProductionAsset asset = _assets.FirstOrDefault(item => item.Id == assetId)
            ?? throw new ProductionDomainException("project.asset.not_found", "The asset is not registered in this project.");
        shot.AttachAsset(asset, usage);
        UpdatedUtc = now;
    }

    public void DetachAssetFromShot(SceneId sceneId, ShotId shotId, AssetId assetId, ShotAssetUsage usage, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).DetachAsset(assetId, usage);
        UpdatedUtc = now;
    }

    public void MoveShotAsset(SceneId sceneId, ShotId shotId, AssetId assetId, ShotAssetUsage usage, int newOrder, DateTimeOffset now)
    {
        EnsureEditable();
        FindShot(sceneId, shotId).MoveAsset(assetId, usage, newOrder);
        UpdatedUtc = now;
    }

    /// <summary>Removes an asset only when no shot or generation record still references it.</summary>
    public ProductionAsset RemoveAsset(AssetId assetId, DateTimeOffset now)
    {
        EnsureEditable();
        ProductionAsset asset = _assets.FirstOrDefault(item => item.Id == assetId)
            ?? throw new ProductionDomainException("project.asset.not_found", "The asset is not registered in this project.");

        bool attachedToShot = _scenes.SelectMany(scene => scene.Shots)
            .Any(shot => shot.Assets.Any(link => link.AssetId == assetId));
        bool retainedByGeneration = asset.SourceGenerationJobId.HasValue || _generationJobs.Any(job => job.OutputAssetIds.Contains(assetId));
        if (attachedToShot || retainedByGeneration)
            throw new ProductionDomainException("project.asset.in_use",
                "The asset is still referenced by a shot or generation history. Detach shot references first; generation outputs are retained as immutable history.");

        _assets.Remove(asset);
        UpdatedUtc = now;
        return asset;
    }

    public ProductionAsset AddAsset(ProductionAsset asset, DateTimeOffset now)
    {
        EnsureEditable();
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.ProjectId != Id)
            throw new ProductionDomainException("project.asset.cross_project", "An asset must belong to the project that owns it.");
        if (_assets.Any(existing => existing.Id == asset.Id))
            throw new ProductionDomainException("project.asset.duplicate", "The asset ID already exists in this project.");
        _assets.Add(asset);
        UpdatedUtc = now;
        return asset;
    }

    public ProductionGenerationJob CreateGenerationJob(
        string engineKey,
        string prompt,
        string negativePrompt,
        IReadOnlyDictionary<string, string> settings,
        DateTimeOffset now,
        SceneId? sceneId = null,
        ShotId? shotId = null)
    {
        EnsureEditable();
        ProductionScene selectedScene = null;
        if (sceneId.HasValue)
        {
            selectedScene = _scenes.FirstOrDefault(scene => scene.Id == sceneId.Value)
                ?? throw new ProductionDomainException("project.generation.scene_not_found", "The generation scene does not belong to this project.");
            if (selectedScene.Status == SceneStatus.Archived)
                throw new ProductionDomainException("project.generation.scene_archived", "Generation cannot target an archived scene.");
        }
        if (shotId.HasValue)
        {
            ProductionShot selectedShot = selectedScene?.Shots.FirstOrDefault(shot => shot.Id == shotId.Value)
                ?? throw new ProductionDomainException("project.generation.shot_not_found", "The generation shot does not belong to the selected project scene.");
            if (selectedShot.Status == ShotStatus.Archived)
                throw new ProductionDomainException("project.generation.shot_archived", "Generation cannot target an archived shot.");
        }
        ProductionGenerationJob job = new(GenerationJobId.New(), Id, sceneId, shotId, engineKey, prompt, negativePrompt, settings, now);
        _generationJobs.Add(job);
        UpdatedUtc = now;
        return job;
    }

    public void SetGenerationDispatchReference(GenerationJobId jobId, string reference, DateTimeOffset now)
    {
        EnsureEditable();
        FindJob(jobId).SetDispatchReference(reference, now);
        UpdatedUtc = now;
    }

    public void StartGenerationJob(GenerationJobId jobId, DateTimeOffset now)
    {
        EnsureEditable();
        FindJob(jobId).Start(now);
        UpdatedUtc = now;
    }

    public void ReportGenerationProgress(GenerationJobId jobId, int progress, DateTimeOffset now)
    {
        EnsureEditable();
        FindJob(jobId).ReportProgress(progress, now);
        UpdatedUtc = now;
    }

    public void FailGenerationJob(GenerationJobId jobId, string errorCode, string errorMessage, DateTimeOffset now)
    {
        EnsureEditable();
        FindJob(jobId).Fail(errorCode, errorMessage, now);
        UpdatedUtc = now;
    }

    public void CancelGenerationJob(GenerationJobId jobId, DateTimeOffset now)
    {
        EnsureEditable();
        FindJob(jobId).Cancel(now);
        UpdatedUtc = now;
    }

    public void CompleteGenerationJob(GenerationJobId jobId, IEnumerable<AssetId> outputAssetIds, DateTimeOffset now)
    {
        EnsureEditable();
        ProductionGenerationJob job = FindJob(jobId);
        List<AssetId> outputs = outputAssetIds?.Distinct().ToList() ?? [];
        if (outputs.Any(id => !_assets.Any(asset => asset.Id == id)))
            throw new ProductionDomainException("project.generation.output_not_owned", "Generation outputs must be registered in the same project asset library.");
        if (outputs.Any(id => _assets.First(asset => asset.Id == id).SourceGenerationJobId.HasValue
            && _assets.First(asset => asset.Id == id).SourceGenerationJobId != jobId))
            throw new ProductionDomainException("project.generation.output_job_mismatch", "A generated asset cannot be attributed to a different generation job.");
        ProductionShot associatedShot = job.ShotId.HasValue
            ? FindShot(job.SceneId.Value, job.ShotId.Value)
            : null;
        job.Complete(outputs, now);
        if (associatedShot is not null)
        {
            foreach (AssetId outputId in outputs)
            {
                // A restored aggregate may already contain the durable shot/output link.
                // Completion must preserve that link rather than fail or create a duplicate.
                if (!associatedShot.Assets.Any(link => link.AssetId == outputId && link.Usage == ShotAssetUsage.Output))
                    associatedShot.AttachAsset(_assets.First(asset => asset.Id == outputId), ShotAssetUsage.Output);
            }
        }
        UpdatedUtc = now;
    }

    public ProductionGenerationJob FindJob(GenerationJobId jobId)
        => _generationJobs.FirstOrDefault(job => job.Id == jobId)
            ?? throw new ProductionDomainException("project.generation.not_found", "The generation job does not belong to this project.");

    public ProductionScene FindScene(SceneId sceneId)
        => _scenes.FirstOrDefault(scene => scene.Id == sceneId)
            ?? throw new ProductionDomainException("project.scene.not_found", "The scene does not belong to this project.");

    public ProductionShot FindShot(SceneId sceneId, ShotId shotId)
        => FindScene(sceneId).Shots.FirstOrDefault(shot => shot.Id == shotId)
            ?? throw new ProductionDomainException("project.shot.not_found", "The shot does not belong to the selected project scene.");

    internal void RestoreUpdatedUtc(DateTimeOffset updatedUtc) => UpdatedUtc = updatedUtc;

    private void EnsureEditable()
    {
        if (Status == ProjectStatus.Archived)
            throw new ProductionDomainException("project.archived", "An archived project cannot be modified.");
    }
}
