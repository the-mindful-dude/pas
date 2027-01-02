using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Studio.Production.Application;
using Studio.Production.Domain;
using Studio.Production.Persistence;

namespace Studio.Tests;

[TestFixture]
public sealed class ProductionGenerationExecutionTests
{
    private sealed class Repository : IProductionProjectRepository
    {
        private readonly Dictionary<ProjectId, ProductionProject> _projects = [];
        private readonly Dictionary<ProjectId, long> _versions = [];
        public Task<ProductionProject> GetAsync(ProjectId id, CancellationToken token) { token.ThrowIfCancellationRequested(); _projects.TryGetValue(id, out ProductionProject project); return Task.FromResult(project); }
        public Task<IReadOnlyList<ProductionProject>> ListAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.FromResult<IReadOnlyList<ProductionProject>>(_projects.Values.ToArray()); }
        public Task<ProductionProjectRecord> GetVersionedAsync(ProjectId id, CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.FromResult(_projects.TryGetValue(id, out ProductionProject project) ? new ProductionProjectRecord(project, _versions[id]) : null); }
        public Task<IReadOnlyList<ProductionProjectRecord>> ListVersionedAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.FromResult<IReadOnlyList<ProductionProjectRecord>>(_projects.Values.Select(project => new ProductionProjectRecord(project, _versions[project.Id])).ToArray()); }
        public Task AddAsync(ProductionProject project, CancellationToken token) { token.ThrowIfCancellationRequested(); if (!_projects.TryAdd(project.Id, project)) throw new InvalidOperationException("Duplicate project."); _versions.Add(project.Id, 1); return Task.CompletedTask; }
        public Task SaveAsync(ProductionProject project, long expected, CancellationToken token) { token.ThrowIfCancellationRequested(); if (!_versions.TryGetValue(project.Id, out long current) || current != expected) throw new ProductionConcurrencyException("Stale test version."); _projects[project.Id] = project; _versions[project.Id] = current + 1; return Task.CompletedTask; }
    }
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4];

    [Test]
    public async Task LiveExecutionPersistsProgressOutputsAndCompletionOnTheOriginatingShot()
    {
        Repository repository = new();
        ProductionProject project = new(ProjectId.New(), "Feature", Now);
        ProductionScene scene = project.AddScene("Opening", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Hero reveal", Now);
        await repository.AddAsync(project, CancellationToken.None);
        FixedTimeProvider clock = new(Now.AddMinutes(1));
        ProductionProjectService projects = new(repository, clock);
        ProductionGenerationService generation = new(repository, clock);
        ProductionGenerationOutputService outputs = new(new InMemoryProductionMediaStorage(), generation);
        ProductionGenerationExecutionService executions = new(projects, generation, outputs);
        ProductionGenerationExecution execution = await executions.BeginAsync(new(project.Id, scene.Id, shot.Id),
            "comfyui", "cinematic sunrise", "blur", new Dictionary<string, string> { ["model"] = "test-model", ["steps"] = "24" },
            "t2i-request:42:1", CancellationToken.None);
        execution.QueueProgress(30);
        execution.QueueProgress(32);
        execution.QueueProgress(68);
        execution.QueueOutput("request-42/batch-1/output-0", Png, "frame.png");
        await execution.CompleteAsync(CancellationToken.None);
        ProductionProject persisted = await repository.GetAsync(project.Id, CancellationToken.None);
        ProductionGenerationJob job = persisted.FindJob(execution.JobId);
        Assert.That(job.Status, Is.EqualTo(GenerationJobStatus.Succeeded));
        Assert.That(job.Progress, Is.EqualTo(100));
        Assert.That(job.DispatchReference, Is.EqualTo("t2i-request:42:1"));
        Assert.That(job.OutputAssetIds, Has.Count.EqualTo(1));
        ProductionAsset asset = persisted.Assets.Single();
        Assert.That(asset.SourceGenerationJobId, Is.EqualTo(job.Id));
        Assert.That(asset.Origin, Is.EqualTo(AssetOrigin.Generated));
        Assert.That(persisted.FindShot(scene.Id, shot.Id).Assets, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task BackendFailureTransitionsTheDurableJobToFailed()
    {
        Repository repository = new();
        ProductionProject project = new(ProjectId.New(), "Feature", Now);
        ProductionScene scene = project.AddScene("Opening", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Hero reveal", Now);
        await repository.AddAsync(project, CancellationToken.None);
        FixedTimeProvider clock = new(Now.AddMinutes(1));
        ProductionProjectService projects = new(repository, clock);
        ProductionGenerationService generation = new(repository, clock);
        ProductionGenerationExecutionService executions = new(projects, generation,
            new ProductionGenerationOutputService(new InMemoryProductionMediaStorage(), generation));
        ProductionGenerationExecution execution = await executions.BeginAsync(new(project.Id, scene.Id, shot.Id),
            "comfyui", "prompt", "", new Dictionary<string, string>(), "t2i-request:43:2", CancellationToken.None);
        await execution.FailAsync("generation.backend_failed", "Backend disconnected.", CancellationToken.None);
        ProductionGenerationJob job = (await repository.GetAsync(project.Id, CancellationToken.None)).FindJob(execution.JobId);
        Assert.That(job.Status, Is.EqualTo(GenerationJobStatus.Failed));
        Assert.That(job.ErrorCode, Is.EqualTo("generation.backend_failed"));
    }

    [Test]
    public async Task ToolOnlyObjectBuilderOutputUsesTheSameDurableShotLifecycle()
    {
        Repository repository = new();
        ProductionProject project = new(ProjectId.New(), "Feature", Now);
        ProductionScene scene = project.AddScene("Opening", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Hero reveal", Now);
        await repository.AddAsync(project, CancellationToken.None);
        FixedTimeProvider clock = new(Now.AddMinutes(1));
        ProductionProjectService projects = new(repository, clock);
        ProductionGenerationService generation = new(repository, clock);
        ProductionGenerationOutputService outputs = new(new InMemoryProductionMediaStorage(), generation);
        ProductionGenerationExecutionService executions = new(projects, generation, outputs);
        ProductionGenerationExecution execution = await executions.BeginAsync(new(project.Id, scene.Id, shot.Id),
            "pas.object-builder", "build a hero image", "", new Dictionary<string, string>(),
            "t2i-request:44:1:object-builder", CancellationToken.None);
        execution.QueueOutput("object-builder:request-44:final", Png, "object-builder-final.png");
        await execution.CompleteAsync(CancellationToken.None);
        ProductionProject persisted = await repository.GetAsync(project.Id, CancellationToken.None);
        ProductionGenerationJob job = persisted.FindJob(execution.JobId);
        Assert.That(job.EngineKey, Is.EqualTo("pas.object-builder"));
        Assert.That(job.DispatchReference, Is.EqualTo("t2i-request:44:1:object-builder"));
        Assert.That(job.Status, Is.EqualTo(GenerationJobStatus.Succeeded));
        Assert.That(job.OutputAssetIds, Has.Count.EqualTo(1));
        Assert.That(persisted.FindShot(scene.Id, shot.Id).Assets, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task BoundedOutputQueueAppliesBackpressureWithoutDroppingFinalOutputs()
    {
        Repository repository = new();
        ProductionProject project = new(ProjectId.New(), "Feature", Now);
        ProductionScene scene = project.AddScene("Opening", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Hero reveal", Now);
        await repository.AddAsync(project, CancellationToken.None);
        FixedTimeProvider clock = new(Now.AddMinutes(1));
        ProductionProjectService projects = new(repository, clock);
        ProductionGenerationService generation = new(repository, clock);
        ProductionGenerationOutputService outputs = new(new InMemoryProductionMediaStorage(), generation);
        ProductionGenerationExecutionService executions = new(projects, generation, outputs);
        ProductionGenerationExecution execution = await executions.BeginAsync(new(project.Id, scene.Id, shot.Id),
            "comfyui", "multi-frame sequence", "", new Dictionary<string, string>(), "t2i-request:45:1", CancellationToken.None);

        const int outputCount = 12;
        for (int index = 0; index < outputCount; index++)
            execution.QueueOutput("request-45/output-" + index, Png, "frame-" + index + ".png");

        await execution.CompleteAsync(CancellationToken.None);
        Assert.Throws<InvalidOperationException>(() => execution.QueueOutput("late-output", Png, "late.png"));

        ProductionProject persisted = await repository.GetAsync(project.Id, CancellationToken.None);
        ProductionGenerationJob job = persisted.FindJob(execution.JobId);
        Assert.That(job.Status, Is.EqualTo(GenerationJobStatus.Succeeded));
        Assert.That(job.OutputAssetIds, Has.Count.EqualTo(outputCount));
        Assert.That(persisted.Assets, Has.Count.EqualTo(outputCount));
        Assert.That(persisted.FindShot(scene.Id, shot.Id).Assets, Has.Count.EqualTo(outputCount));
    }

    [Test]
    public async Task CompletingWithoutARegisteredOutputFailsTheJobAndPropagatesAnError()
    {
        Repository repository = new();
        ProductionProject project = new(ProjectId.New(), "Feature", Now);
        ProductionScene scene = project.AddScene("Opening", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Hero reveal", Now);
        await repository.AddAsync(project, CancellationToken.None);
        FixedTimeProvider clock = new(Now.AddMinutes(1));
        ProductionProjectService projects = new(repository, clock);
        ProductionGenerationService generation = new(repository, clock);
        ProductionGenerationExecutionService executions = new(projects, generation,
            new ProductionGenerationOutputService(new InMemoryProductionMediaStorage(), generation));
        ProductionGenerationExecution execution = await executions.BeginAsync(new(project.Id, scene.Id, shot.Id),
            "comfyui", "missing output", "", new Dictionary<string, string>(), "t2i-request:46:1", CancellationToken.None);

        ProductionApplicationException error = Assert.ThrowsAsync<ProductionApplicationException>(
            () => execution.CompleteAsync(CancellationToken.None));
        Assert.That(error.Code, Is.EqualTo("generation.output.none"));

        ProductionGenerationJob persisted = (await repository.GetAsync(project.Id, CancellationToken.None)).FindJob(execution.JobId);
        Assert.That(persisted.Status, Is.EqualTo(GenerationJobStatus.Failed));
        Assert.That(persisted.ErrorCode, Is.EqualTo("generation.output.none"));
    }

    [Test]
    public void ContextParserRequiresAllThreeStableIdentifiers()
    {
        Assert.That(ProductionGenerationContext.TryRead(new Dictionary<string, object>(), out _), Is.False);
        Dictionary<string, object> incomplete = new()
        {
            [ProductionGenerationContext.ProjectMetadataKey] = ProjectId.New().ToString(),
            [ProductionGenerationContext.SceneMetadataKey] = SceneId.New().ToString()
        };
        ProductionDomainException error = Assert.Throws<ProductionDomainException>(() => ProductionGenerationContext.TryRead(incomplete, out _));
        Assert.That(error.Code, Is.EqualTo("generation.context.invalid"));
    }
}
