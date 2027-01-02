using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Studio.Production.Domain;

namespace Studio.Production.Application;

public sealed record ProductionGenerationContext(ProjectId ProjectId, SceneId SceneId, ShotId ShotId)
{
    public const string ProjectMetadataKey = "pas_production_project_id";
    public const string SceneMetadataKey = "pas_production_scene_id";
    public const string ShotMetadataKey = "pas_production_shot_id";

    public static bool TryRead(IReadOnlyDictionary<string, object> metadata, out ProductionGenerationContext context)
    {
        context = null;
        if (metadata is null) return false;
        bool hasProject = metadata.ContainsKey(ProjectMetadataKey), hasScene = metadata.ContainsKey(SceneMetadataKey), hasShot = metadata.ContainsKey(ShotMetadataKey);
        if (!hasProject && !hasScene && !hasShot) return false;
        string projectText = metadata.TryGetValue(ProjectMetadataKey, out object projectValue) ? Convert.ToString(projectValue, CultureInfo.InvariantCulture) : null;
        string sceneText = metadata.TryGetValue(SceneMetadataKey, out object sceneValue) ? Convert.ToString(sceneValue, CultureInfo.InvariantCulture) : null;
        string shotText = metadata.TryGetValue(ShotMetadataKey, out object shotValue) ? Convert.ToString(shotValue, CultureInfo.InvariantCulture) : null;
        if (!hasProject || !hasScene || !hasShot
            || !Guid.TryParse(projectText, out Guid projectGuid)
            || !Guid.TryParse(sceneText, out Guid sceneGuid)
            || !Guid.TryParse(shotText, out Guid shotGuid))
            throw new ProductionDomainException("generation.context.invalid", "The production handoff is incomplete or contains invalid identifiers.");
        context = new(new ProjectId(projectGuid), new SceneId(sceneGuid), new ShotId(shotGuid));
        if (context.ProjectId.IsEmpty || context.SceneId.IsEmpty || context.ShotId.IsEmpty)
            throw new ProductionDomainException("generation.context.invalid", "The production handoff contains an empty identifier.");
        return true;
    }
}

public sealed class ProductionGenerationExecutionService(ProductionProjectService projects, ProductionGenerationService generation, ProductionGenerationOutputService outputs)
{
    private readonly ProductionProjectService _projects = projects ?? throw new ArgumentNullException(nameof(projects));
    private readonly ProductionGenerationService _generation = generation ?? throw new ArgumentNullException(nameof(generation));
    private readonly ProductionGenerationOutputService _outputs = outputs ?? throw new ArgumentNullException(nameof(outputs));

    public async Task<ProductionGenerationExecution> BeginAsync(ProductionGenerationContext context, string engineKey,
        string prompt, string negativePrompt, IReadOnlyDictionary<string, string> settings, string dispatchReference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ProductionProjectRecord record = await _projects.GetVersionedAsync(context.ProjectId, cancellationToken);
        ProductionGenerationJob job = await _generation.CreateAsync(context.ProjectId, engineKey, prompt, negativePrompt,
            settings, context.SceneId, context.ShotId, record.Version, cancellationToken);
        try
        {
            await MutateWithRetryAsync(context.ProjectId,
                (version, token) => _generation.SetDispatchReferenceAsync(context.ProjectId, job.Id, dispatchReference, version, token), cancellationToken);
            await MutateWithRetryAsync(context.ProjectId,
                (version, token) => _generation.StartAsync(context.ProjectId, job.Id, version, token), cancellationToken);
        }
        catch (Exception exception)
        {
            try
            {
                ProductionProjectRecord latest = await _projects.GetVersionedAsync(context.ProjectId, CancellationToken.None);
                ProductionGenerationJob current = latest.Project.FindJob(job.Id);
                if (current.Status is GenerationJobStatus.Queued or GenerationJobStatus.Running)
                    await _generation.FailAsync(context.ProjectId, job.Id, "generation.start_failed", exception.Message, latest.Version, CancellationToken.None);
            }
            catch { }
            throw;
        }
        return new(_projects, _generation, _outputs, context.ProjectId, job.Id);
    }

    private async Task MutateWithRetryAsync(ProjectId projectId, Func<long, CancellationToken, Task> mutation, CancellationToken cancellationToken)
    {
        ProductionConcurrencyException lastConflict = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            ProductionProjectRecord latest = await _projects.GetVersionedAsync(projectId, cancellationToken);
            try { await mutation(latest.Version, cancellationToken); return; }
            catch (ProductionConcurrencyException exception) when (attempt < 5) { lastConflict = exception; }
        }
        throw lastConflict ?? new ProductionConcurrencyException("The production changed repeatedly while the generation job was starting.");
    }
}

/// <summary>Serializes live backend progress and output callbacks into versioned production aggregate updates.</summary>
public sealed class ProductionGenerationExecution
{
    private sealed record WorkItem(int? Progress, string OutputIdentity, byte[] Bytes, string FileName);
    private readonly ProductionProjectService _projects;
    private readonly ProductionGenerationService _generation;
    private readonly ProductionGenerationOutputService _outputs;
    private readonly ProjectId _projectId;
    private readonly GenerationJobId _jobId;
    private readonly Channel<WorkItem> _queue = Channel.CreateUnbounded<WorkItem>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly Task _worker;
    private readonly List<AssetId> _outputAssetIds = [];
    private Exception _workerFailure;
    private int _lastQueuedProgress = -5;
    private int _nextOutputSequence;
    private int _closed;

    internal ProductionGenerationExecution(ProductionProjectService projects, ProductionGenerationService generation,
        ProductionGenerationOutputService outputs, ProjectId projectId, GenerationJobId jobId)
    {
        _projects = projects; _generation = generation; _outputs = outputs; _projectId = projectId; _jobId = jobId;
        _worker = ProcessQueueAsync();
    }

    public GenerationJobId JobId => _jobId;

    public int NextOutputSequence() => Interlocked.Increment(ref _nextOutputSequence) - 1;

    public void QueueProgress(int progress)
    {
        if (Volatile.Read(ref _closed) != 0) return;
        progress = Math.Clamp(progress, 0, 99);
        while (true)
        {
            int previous = Volatile.Read(ref _lastQueuedProgress);
            if (progress <= previous || (progress < 99 && progress - previous < 5)) return;
            if (Interlocked.CompareExchange(ref _lastQueuedProgress, progress, previous) == previous) break;
        }
        _queue.Writer.TryWrite(new(progress, null, null, null));
    }

    public void QueueOutput(string outputIdentity, byte[] bytes, string fileName)
    {
        if (Volatile.Read(ref _closed) != 0 || bytes is null || bytes.Length == 0) return;
        _queue.Writer.TryWrite(new(null, outputIdentity, bytes, fileName));
    }

    public async Task CompleteAsync(CancellationToken cancellationToken)
    {
        await CloseAndDrainAsync();
        if (_workerFailure is not null)
        {
            await TryFailAsync("generation.output.ingestion_failed", _workerFailure.Message, cancellationToken);
            throw new ProductionApplicationException("generation.output.ingestion_failed", "The generation completed, but an output could not be attached to the production.");
        }
        if (_outputAssetIds.Count == 0)
        {
            await TryFailAsync("generation.output.none", "The backend completed without a registered production output.", cancellationToken);
            return;
        }
        await MutateWithRetryAsync((version, token) => _generation.CompleteAsync(_projectId, _jobId, _outputAssetIds, version, token), cancellationToken);
    }

    public async Task FailAsync(string errorCode, string errorMessage, CancellationToken cancellationToken)
    {
        await CloseAndDrainAsync();
        await TryFailAsync(errorCode, errorMessage, cancellationToken);
    }

    public async Task CancelAsync(CancellationToken cancellationToken)
    {
        await CloseAndDrainAsync();
        await MutateIfActiveAsync((version, token) => _generation.CancelAsync(_projectId, _jobId, version, token),
            [GenerationJobStatus.Queued, GenerationJobStatus.Running], cancellationToken);
    }

    private async Task CloseAndDrainAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0) _queue.Writer.TryComplete();
        await _worker;
    }

    private async Task ProcessQueueAsync()
    {
        await foreach (WorkItem item in _queue.Reader.ReadAllAsync())
        {
            try
            {
                if (item.Progress.HasValue)
                    await MutateIfActiveAsync((version, token) => _generation.ReportProgressAsync(_projectId, _jobId, item.Progress.Value, version, token),
                        [GenerationJobStatus.Running], CancellationToken.None);
                else if (item.Bytes is not null)
                {
                    ProductionAsset asset = await ImportOutputWithRetryAsync(item, CancellationToken.None);
                    if (!_outputAssetIds.Contains(asset.Id)) _outputAssetIds.Add(asset.Id);
                }
            }
            catch (Exception exception) { _workerFailure ??= exception; }
        }
    }

    private async Task<ProductionAsset> ImportOutputWithRetryAsync(WorkItem item, CancellationToken cancellationToken)
    {
        ProductionConcurrencyException lastConflict = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            ProductionProjectRecord record = await _projects.GetVersionedAsync(_projectId, cancellationToken);
            try
            {
                using MemoryStream content = new(item.Bytes, writable: false);
                return await _outputs.ImportOutputAsync(_projectId, _jobId, item.OutputIdentity, content, item.FileName, record.Version, cancellationToken);
            }
            catch (ProductionConcurrencyException exception) when (attempt < 5) { lastConflict = exception; }
        }
        throw lastConflict ?? new ProductionConcurrencyException("The production changed repeatedly while a generation output was being registered.");
    }

    private async Task MutateWithRetryAsync(Func<long, CancellationToken, Task> mutation, CancellationToken cancellationToken)
    {
        ProductionConcurrencyException lastConflict = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            ProductionProjectRecord record = await _projects.GetVersionedAsync(_projectId, cancellationToken);
            try { await mutation(record.Version, cancellationToken); return; }
            catch (ProductionConcurrencyException exception) when (attempt < 5) { lastConflict = exception; }
        }
        throw lastConflict ?? new ProductionConcurrencyException("The production changed repeatedly during generation lifecycle updates.");
    }

    private async Task MutateIfActiveAsync(Func<long, CancellationToken, Task> mutation, GenerationJobStatus[] allowedStatuses, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            ProductionProjectRecord record = await _projects.GetVersionedAsync(_projectId, cancellationToken);
            if (!allowedStatuses.Contains(record.Project.FindJob(_jobId).Status)) return;
            try { await mutation(record.Version, cancellationToken); return; }
            catch (ProductionConcurrencyException) when (attempt < 5) { }
        }
        throw new ProductionConcurrencyException("The production changed repeatedly during a generation lifecycle update.");
    }

    private Task TryFailAsync(string errorCode, string errorMessage, CancellationToken cancellationToken)
        => MutateIfActiveAsync((version, token) => _generation.FailAsync(_projectId, _jobId, errorCode, errorMessage, version, token),
            [GenerationJobStatus.Queued, GenerationJobStatus.Running], cancellationToken);
}
