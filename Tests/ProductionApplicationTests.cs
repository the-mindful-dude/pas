using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Studio.Production.Application;
using Studio.Production.Domain;

namespace Studio.Tests;

/// <summary>Tests application use cases without a database, web host or generation backend.</summary>
[TestFixture]
public class ProductionApplicationTests
{
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InMemoryProjectRepository : IProductionProjectRepository
    {
        public readonly Dictionary<ProjectId, ProductionProject> Items = [];
        public long LastExpectedVersion = -1;

        public Task<ProductionProject> GetAsync(ProjectId projectId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Items.TryGetValue(projectId, out ProductionProject project);
            return Task.FromResult(project);
        }

        public Task<IReadOnlyList<ProductionProject>> ListAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<ProductionProject>>(new List<ProductionProject>(Items.Values));
        }

        public Task AddAsync(ProductionProject project, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Items.TryAdd(project.Id, project)) throw new InvalidOperationException("Duplicate project.");
            return Task.CompletedTask;
        }

        public Task SaveAsync(ProductionProject project, long expectedVersion, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Items.ContainsKey(project.Id)) throw new InvalidOperationException("Project missing.");
            LastExpectedVersion = expectedVersion;
            Items[project.Id] = project;
            return Task.CompletedTask;
        }
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task CreateAsyncUsesInjectedClockAndPersistsIndependentProject()
    {
        InMemoryProjectRepository repository = new();
        ProductionProjectService service = new(repository, new FixedTimeProvider(Now));

        ProductionProject project = await service.CreateAsync("Series", "Season one", CancellationToken.None);

        Assert.That(repository.Items, Contains.Key(project.Id));
        Assert.That(project.CreatedUtc, Is.EqualTo(Now));
        Assert.That(project.Description, Is.EqualTo("Season one"));
        Assert.That(project.Status, Is.EqualTo(ProjectStatus.Draft));
    }

    [Test]
    public async Task AddSceneAndArchiveUseExpectedRepositoryVersion()
    {
        InMemoryProjectRepository repository = new();
        ProductionProjectService service = new(repository, new FixedTimeProvider(Now));
        ProductionProject project = await service.CreateAsync("Project", "", CancellationToken.None);

        ProductionScene scene = await service.AddSceneAsync(project.Id, "Scene 01", 7, CancellationToken.None);
        Assert.That(scene.Order, Is.Zero);
        Assert.That(repository.LastExpectedVersion, Is.EqualTo(7));

        await service.ArchiveAsync(project.Id, 8, CancellationToken.None);
        Assert.That(project.Status, Is.EqualTo(ProjectStatus.Archived));
        Assert.That(repository.LastExpectedVersion, Is.EqualTo(8));
    }

    [Test]
    public async Task RenameAndSceneReorderPersistAgainstExpectedVersion()
    {
        InMemoryProjectRepository repository = new();
        ProductionProjectService service = new(repository, new FixedTimeProvider(Now));
        ProductionProject project = await service.CreateAsync("Before", "", CancellationToken.None);
        ProductionScene first = await service.AddSceneAsync(project.Id, "First", 1, CancellationToken.None);
        ProductionScene second = await service.AddSceneAsync(project.Id, "Second", 2, CancellationToken.None);

        await service.RenameAsync(project.Id, "After", 3, CancellationToken.None);
        await service.MoveSceneAsync(project.Id, second.Id, 0, 4, CancellationToken.None);
        await service.UpdateDescriptionAsync(project.Id, "Updated description", 5, CancellationToken.None);
        await service.ActivateAsync(project.Id, 6, CancellationToken.None);

        Assert.That(project.Name, Is.EqualTo("After"));
        Assert.That(project.Description, Is.EqualTo("Updated description"));
        Assert.That(project.Scenes[0].Id, Is.EqualTo(second.Id));
        Assert.That(project.Scenes[1].Id, Is.EqualTo(first.Id));
        Assert.That(project.Status, Is.EqualTo(ProjectStatus.Active));
        Assert.That(repository.LastExpectedVersion, Is.EqualTo(6));
        Assert.That(await service.ListAsync(CancellationToken.None), Has.Count.EqualTo(1));
    }

    [Test]
    public void DispatchMapperPreservesProductionAssociationsWithoutBackendTypes()
    {
        ProductionProject project = new(ProjectId.New(), "Dispatch", Now);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        Dictionary<string, string> settings = new() { ["width"] = "1280", ["height"] = "720" };
        ProductionGenerationJob job = project.CreateGenerationJob("video", "wide shot", "blur", settings, Now, scene.Id, shot.Id);
        settings["width"] = "512";

        GenerationDispatchRequest request = GenerationDispatchMapper.From(job);

        Assert.That(request.JobId, Is.EqualTo(job.Id));
        Assert.That(request.ProjectId, Is.EqualTo(project.Id));
        Assert.That(request.SceneId, Is.EqualTo(scene.Id));
        Assert.That(request.ShotId, Is.EqualTo(shot.Id));
        Assert.That(request.EngineKey, Is.EqualTo("video"));
        Assert.That(request.Prompt, Is.EqualTo("wide shot"));
        Assert.That(request.Settings["width"], Is.EqualTo("1280"));
        Assert.Throws<System.NotSupportedException>(() => ((IDictionary<string, string>)request.Settings).Add("seed", "1"));
    }

    [Test]
    public async Task WorkspaceAndGenerationServicesPreserveAggregateOwnership()
    {
        InMemoryProjectRepository repository = new();
        FixedTimeProvider clock = new(Now);
        ProductionProjectService projectService = new(repository, clock);
        ProductionWorkspaceService workspace = new(repository, clock);
        ProductionGenerationService generation = new(repository, clock);
        ProductionProject project = await projectService.CreateAsync("Production", "", CancellationToken.None);
        ProductionScene scene = await projectService.AddSceneAsync(project.Id, "Scene 01", 1, CancellationToken.None);
        ProductionShot shot = await workspace.AddShotAsync(project.Id, scene.Id, "Shot 01", 2, CancellationToken.None);

        ProductionAsset output = new(AssetId.New(), project.Id, AssetMediaKind.Video, AssetOrigin.Generated, "projects/production/output-01", Now);
        await workspace.AddAssetAsync(project.Id, output, 3, CancellationToken.None);
        await workspace.UpdateShotPromptsAsync(project.Id, scene.Id, shot.Id, "A cinematic wide shot", "low quality", 4, CancellationToken.None);
        await workspace.AttachAssetAsync(project.Id, scene.Id, shot.Id, output.Id, ShotAssetUsage.Output, 5, CancellationToken.None);

        ProductionGenerationJob job = await generation.CreateAsync(
            project.Id, "video", shot.Prompt, shot.NegativePrompt,
            new Dictionary<string, string> { ["duration"] = "5" },
            scene.Id, shot.Id, 6, CancellationToken.None);
        await generation.SetDispatchReferenceAsync(project.Id, job.Id, "adapter-job-42", 7, CancellationToken.None);
        await generation.StartAsync(project.Id, job.Id, 8, CancellationToken.None);
        await generation.ReportProgressAsync(project.Id, job.Id, 75, 9, CancellationToken.None);
        await generation.CompleteAsync(project.Id, job.Id, new[] { output.Id }, 10, CancellationToken.None);

        Assert.That(shot.Assets[0].AssetId, Is.EqualTo(output.Id));
        Assert.That(shot.Prompt, Is.EqualTo("A cinematic wide shot"));
        Assert.That(job.Status, Is.EqualTo(GenerationJobStatus.Succeeded));
        Assert.That(job.DispatchReference, Is.EqualTo("adapter-job-42"));
        Assert.That(job.OutputAssetIds, Is.EquivalentTo(new[] { output.Id }));
        Assert.That(repository.LastExpectedVersion, Is.EqualTo(10));
    }

    [Test]
    public void GetAsyncReturnsStableNotFoundError()
    {
        ProductionProjectService service = new(new InMemoryProjectRepository(), new FixedTimeProvider(Now));
        ProductionApplicationException error = Assert.ThrowsAsync<ProductionApplicationException>(
            async () => await service.GetAsync(ProjectId.New(), CancellationToken.None));
        Assert.That(error.Code, Is.EqualTo("project.not_found"));
    }

    [Test]
    public async Task CancellationIsForwardedToRepository()
    {
        InMemoryProjectRepository repository = new();
        ProductionProjectService service = new(repository, new FixedTimeProvider(Now));
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(
            async () => await service.CreateAsync("Cancelled", "", cancellation.Token));
    }
}
