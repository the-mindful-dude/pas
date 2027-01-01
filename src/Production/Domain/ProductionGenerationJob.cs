using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Studio.Production.Domain;

/// <summary>Backend-neutral record of a generation request and its lifecycle.</summary>
public sealed class ProductionGenerationJob
{
    private readonly ReadOnlyDictionary<string, string> _settings;
    private readonly List<AssetId> _outputAssetIds = [];
    private readonly ReadOnlyCollection<AssetId> _outputView;

    public GenerationJobId Id { get; }
    public ProjectId ProjectId { get; }
    public SceneId? SceneId { get; }
    public ShotId? ShotId { get; }
    public string EngineKey { get; }
    public string Prompt { get; }
    public string NegativePrompt { get; }
    public IReadOnlyDictionary<string, string> Settings => _settings;
    public IReadOnlyList<AssetId> OutputAssetIds => _outputView;
    public GenerationJobStatus Status { get; private set; }
    public int Progress { get; private set; }
    public string DispatchReference { get; private set; }
    public string ErrorCode { get; private set; }
    public string ErrorMessage { get; private set; }
    public DateTimeOffset CreatedUtc { get; }
    public DateTimeOffset? StartedUtc { get; private set; }
    public DateTimeOffset UpdatedUtc { get; private set; }
    public DateTimeOffset? FinishedUtc { get; private set; }

    internal ProductionGenerationJob(
        GenerationJobId id,
        ProjectId projectId,
        SceneId? sceneId,
        ShotId? shotId,
        string engineKey,
        string prompt,
        string negativePrompt,
        IReadOnlyDictionary<string, string> settings,
        DateTimeOffset createdUtc)
    {
        if (id.IsEmpty || projectId.IsEmpty)
            throw new ProductionDomainException("generation.identity.invalid", "A generation job requires valid project and job IDs.");
        if (shotId.HasValue && !sceneId.HasValue)
            throw new ProductionDomainException("generation.scene.required", "A shot-associated generation job must also identify its scene.");
        Id = id;
        ProjectId = projectId;
        SceneId = sceneId;
        ShotId = shotId;
        EngineKey = ProductionShot.RequireText(engineKey, "generation.engine.empty", "A backend-neutral engine key is required.");
        Prompt = prompt?.Trim() ?? "";
        NegativePrompt = negativePrompt?.Trim() ?? "";
        Dictionary<string, string> copiedSettings = settings is null
            ? new(StringComparer.Ordinal)
            : new(settings, StringComparer.Ordinal);
        _settings = new ReadOnlyDictionary<string, string>(copiedSettings);
        _outputView = _outputAssetIds.AsReadOnly();
        CreatedUtc = createdUtc;
        UpdatedUtc = createdUtc;
        Status = GenerationJobStatus.Queued;
    }

    internal void SetDispatchReference(string reference, DateTimeOffset now)
    {
        if (Status != GenerationJobStatus.Queued)
            throw InvalidTransition("dispatch reference");
        DispatchReference = ProductionShot.RequireText(reference, "generation.dispatch_reference.empty", "A dispatch reference is required.");
        UpdatedUtc = now;
    }

    internal void Start(DateTimeOffset now)
    {
        if (Status != GenerationJobStatus.Queued)
            throw InvalidTransition("running");
        Status = GenerationJobStatus.Running;
        StartedUtc = now;
        UpdatedUtc = now;
    }

    internal void ReportProgress(int progress, DateTimeOffset now)
    {
        if (Status != GenerationJobStatus.Running)
            throw InvalidTransition("progress");
        if (progress < Progress || progress is < 0 or > 99)
            throw new ProductionDomainException("generation.progress.invalid", "Running job progress must be monotonic and between 0 and 99.");
        Progress = progress;
        UpdatedUtc = now;
    }

    internal void Complete(IEnumerable<AssetId> outputAssetIds, DateTimeOffset now)
    {
        if (Status != GenerationJobStatus.Running)
            throw InvalidTransition("succeeded");
        List<AssetId> outputs = outputAssetIds?.Distinct().ToList() ?? [];
        if (outputs.Count == 0 || outputs.Any(id => id.IsEmpty))
            throw new ProductionDomainException("generation.outputs.invalid", "A successful generation job requires at least one valid output asset.");
        _outputAssetIds.Clear();
        _outputAssetIds.AddRange(outputs);
        Status = GenerationJobStatus.Succeeded;
        Progress = 100;
        UpdatedUtc = now;
        FinishedUtc = now;
    }

    internal void Fail(string errorCode, string errorMessage, DateTimeOffset now)
    {
        if (Status is not (GenerationJobStatus.Queued or GenerationJobStatus.Running))
            throw InvalidTransition("failed");
        ErrorCode = ProductionShot.RequireText(errorCode, "generation.error_code.empty", "A stable error code is required.");
        ErrorMessage = errorMessage?.Trim() ?? "";
        Status = GenerationJobStatus.Failed;
        UpdatedUtc = now;
        FinishedUtc = now;
    }

    internal void Cancel(DateTimeOffset now)
    {
        if (Status is not (GenerationJobStatus.Queued or GenerationJobStatus.Running))
            throw InvalidTransition("cancelled");
        Status = GenerationJobStatus.Cancelled;
        UpdatedUtc = now;
        FinishedUtc = now;
    }

    internal void RestoreUpdatedUtc(DateTimeOffset updatedUtc) => UpdatedUtc = updatedUtc;

    private ProductionDomainException InvalidTransition(string target)
        => new("generation.transition.invalid", $"A generation job in state '{Status}' cannot transition to '{target}'.");
}
