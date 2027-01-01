using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>Application use cases for recording and advancing backend-neutral generation jobs.</summary>
public sealed class ProductionGenerationService(IProductionProjectRepository projects, TimeProvider timeProvider)
{
    private readonly IProductionProjectRepository _projects = projects ?? throw new ArgumentNullException(nameof(projects));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<ProductionAsset> RegisterOutputAssetAsync(
        ProjectId projectId,
        AssetMediaKind mediaKind,
        string storageKey,
        string fileName,
        string mediaType,
        string sha256,
        GenerationJobId sourceJobId,
        long expectedVersion,
        CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        ProductionGenerationJob sourceJob = project.FindJob(sourceJobId);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        ProductionAsset candidate = new(
            AssetId.New(), projectId, mediaKind, AssetOrigin.Generated, storageKey,
            now, fileName, mediaType, sha256, sourceJobId);

        // Backend callbacks may be delivered more than once or retried after a timeout.
        // The source-job/storage-key pair is the stable identity for one output.
        ProductionAsset existing = project.Assets.FirstOrDefault(asset =>
            asset.SourceGenerationJobId == sourceJobId
            && StringComparer.Ordinal.Equals(asset.StorageKey, candidate.StorageKey));
        if (existing is not null)
        {
            bool sameOutput = existing.MediaKind == candidate.MediaKind
                && existing.Origin == candidate.Origin
                && StringComparer.Ordinal.Equals(existing.FileName, candidate.FileName)
                && StringComparer.Ordinal.Equals(existing.MediaType, candidate.MediaType)
                && StringComparer.Ordinal.Equals(existing.Sha256, candidate.Sha256);
            if (!sameOutput)
                throw new ProductionDomainException("generation.output.idempotency_conflict",
                    "The generation job already registered this storage key with different output metadata.");
            return existing;
        }

        if (sourceJob.Status != GenerationJobStatus.Running)
            throw new ProductionDomainException("generation.output.job_not_running", "Output assets can only be registered while their source generation job is running.");
        project.AddAsset(candidate, now);
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
        return candidate;
    }

    public async Task<ProductionGenerationJob> CreateAsync(
        ProjectId projectId,
        string engineKey,
        string prompt,
        string negativePrompt,
        IReadOnlyDictionary<string, string> settings,
        SceneId? sceneId,
        ShotId? shotId,
        long expectedVersion,
        CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        ProductionGenerationJob job = project.CreateGenerationJob(engineKey, prompt, negativePrompt, settings, _timeProvider.GetUtcNow(), sceneId, shotId);
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
        return job;
    }

    public async Task SetDispatchReferenceAsync(ProjectId projectId, GenerationJobId jobId, string dispatchReference, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.SetGenerationDispatchReference(jobId, dispatchReference, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task StartAsync(ProjectId projectId, GenerationJobId jobId, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.StartGenerationJob(jobId, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task ReportProgressAsync(ProjectId projectId, GenerationJobId jobId, int progress, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.ReportGenerationProgress(jobId, progress, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task CompleteAsync(ProjectId projectId, GenerationJobId jobId, IEnumerable<AssetId> outputAssetIds, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        ProductionGenerationJob job = project.FindJob(jobId);
        AssetId[] outputs = outputAssetIds?.Distinct().ToArray() ?? [];
        if (job.Status == GenerationJobStatus.Succeeded
            && job.OutputAssetIds.Count == outputs.Length
            && job.OutputAssetIds.All(id => outputs.Contains(id)))
            return;

        project.CompleteGenerationJob(jobId, outputs, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task FailAsync(ProjectId projectId, GenerationJobId jobId, string errorCode, string errorMessage, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.FailGenerationJob(jobId, errorCode, errorMessage, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task CancelAsync(ProjectId projectId, GenerationJobId jobId, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.CancelGenerationJob(jobId, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    private async Task<ProductionProject> GetProjectAsync(ProjectId projectId, CancellationToken cancellationToken)
        => await _projects.GetAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
}
