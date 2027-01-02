using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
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
        public readonly Dictionary<ProjectId, long> Versions = [];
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

        public Task<ProductionProjectRecord> GetVersionedAsync(ProjectId projectId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Items.TryGetValue(projectId, out ProductionProject project)
                ? new ProductionProjectRecord(project, Versions[projectId])
                : null);
        }

        public Task<IReadOnlyList<ProductionProjectRecord>> ListVersionedAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ProductionProjectRecord> records = Items.Values
                .Select(project => new ProductionProjectRecord(project, Versions[project.Id]))
                .ToList()
                .AsReadOnly();
            return Task.FromResult(records);
        }

        public Task AddAsync(ProductionProject project, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Items.TryAdd(project.Id, project)) throw new InvalidOperationException("Duplicate project.");
            Versions[project.Id] = 1;
            return Task.CompletedTask;
        }

        public Task SaveAsync(ProductionProject project, long expectedVersion, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Items.ContainsKey(project.Id)) throw new InvalidOperationException("Project missing.");
            if (Versions[project.Id] != expectedVersion) throw new ProductionConcurrencyException("Stale test repository version.");
            LastExpectedVersion = expectedVersion;
            Items[project.Id] = project;
            Versions[project.Id] = checked(expectedVersion + 1);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeMediaStorage : IProductionMediaStorage
    {
        private readonly Dictionary<string, byte[]> _files = [];
        public int DeleteCount { get; private set; }
        public int StoreCount { get; private set; }

        public async Task<StoredProductionMedia> StoreAsync(Stream source, string originalFileName, CancellationToken cancellationToken, Guid? stableId = null)
        {
            StoreCount++;
            using MemoryStream buffer = new();
            await source.CopyToAsync(buffer, cancellationToken);
            string key = "media/" + Guid.NewGuid().ToString("N") + ".png";
            _files[key] = buffer.ToArray();
            return new StoredProductionMedia(key, "upload.png", "image/png", new string('a', 64), buffer.Length);
        }

        public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_files.TryGetValue(storageKey, out byte[] bytes))
                throw new ProductionMediaStorageException("media.file.missing", "Missing test media.");
            return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
        {
            DeleteCount++;
            _files.Remove(storageKey);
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

        ProductionScene scene = await service.AddSceneAsync(project.Id, "Scene 01", 1, CancellationToken.None);
        Assert.That(scene.Order, Is.Zero);
        Assert.That(repository.LastExpectedVersion, Is.EqualTo(1));

        await service.ArchiveAsync(project.Id, 2, CancellationToken.None);
        Assert.That(project.Status, Is.EqualTo(ProjectStatus.Archived));
        Assert.That(repository.LastExpectedVersion, Is.EqualTo(2));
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
    public async Task AssetRemovalCommitsMetadataThenDeletesUnreferencedMedia()
    {
        InMemoryProjectRepository repository = new();
        FakeMediaStorage storage = new();
        FixedTimeProvider clock = new(Now);
        ProductionProjectService projects = new(repository, clock);
        ProductionProject project = await projects.CreateAsync("Asset deletion", "", CancellationToken.None);
        ProductionAssetService assets = new(repository, storage, clock);
        ProductionAsset imported = await assets.ImportAsync(project.Id, new MemoryStream([1, 2, 3]),
            "unused.png", null, null, ShotAssetUsage.Reference, 1, CancellationToken.None);

        await assets.RemoveAsync(project.Id, imported.Id, 2, CancellationToken.None);

        Assert.That(repository.Items[project.Id].Assets, Is.Empty);
        Assert.That(repository.Versions[project.Id], Is.EqualTo(3));
        Assert.That(storage.DeleteCount, Is.EqualTo(1));
    }

    [Test]
    public async Task StaleAssetRemovalDoesNotMutateSharedAggregateOrDeleteMedia()
    {
        InMemoryProjectRepository repository = new();
        FakeMediaStorage storage = new();
        FixedTimeProvider clock = new(Now);
        ProductionProjectService projects = new(repository, clock);
        ProductionProject project = await projects.CreateAsync("Stale asset", "", CancellationToken.None);
        ProductionAssetService assets = new(repository, storage, clock);
        ProductionAsset imported = await assets.ImportAsync(project.Id, new MemoryStream([1, 2, 3]),
            "stale.png", null, null, ShotAssetUsage.Reference, 1, CancellationToken.None);
        repository.Versions[project.Id]++;

        ProductionConcurrencyException conflict = Assert.ThrowsAsync<ProductionConcurrencyException>(async () =>
            await assets.RemoveAsync(project.Id, imported.Id, 2, CancellationToken.None));

        Assert.That(conflict, Is.Not.Null);
        Assert.That(repository.Items[project.Id].Assets, Has.Count.EqualTo(1));
        Assert.That(storage.DeleteCount, Is.Zero);
    }

    [Test]
    public async Task AssetRemovalDoesNotDeleteMediaWhenShotStillReferencesIt()
    {
        InMemoryProjectRepository repository = new();
        FakeMediaStorage storage = new();
        FixedTimeProvider clock = new(Now);
        ProductionProjectService projects = new(repository, clock);
        ProductionProject project = await projects.CreateAsync("Referenced asset", "", CancellationToken.None);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        await repository.SaveAsync(project, 1, CancellationToken.None);
        ProductionAssetService assets = new(repository, storage, clock);
        ProductionAsset imported = await assets.ImportAsync(project.Id, new MemoryStream([1, 2, 3]),
            "reference.png", scene.Id, shot.Id, ShotAssetUsage.Reference, 2, CancellationToken.None);

        ProductionDomainException inUse = Assert.ThrowsAsync<ProductionDomainException>(async () =>
            await assets.RemoveAsync(project.Id, imported.Id, 3, CancellationToken.None));

        Assert.That(inUse.Code, Is.EqualTo("project.asset.in_use"));
        Assert.That(storage.DeleteCount, Is.Zero);
        Assert.That(repository.Items[project.Id].Assets, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DetachingShotReferenceAllowsLaterAssetRemoval()
    {
        InMemoryProjectRepository repository = new();
        FakeMediaStorage storage = new();
        FixedTimeProvider clock = new(Now);
        ProductionProjectService projects = new(repository, clock);
        ProductionProject project = await projects.CreateAsync("Detach lifecycle", "", CancellationToken.None);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        await repository.SaveAsync(project, 1, CancellationToken.None);
        ProductionAssetService assets = new(repository, storage, clock);
        ProductionAsset imported = await assets.ImportAsync(project.Id, new MemoryStream([1, 2, 3]),
            "reference.png", scene.Id, shot.Id, ShotAssetUsage.Reference, 2, CancellationToken.None);
        ProductionWorkspaceService workspace = new(repository, clock);

        await workspace.DetachAssetAsync(project.Id, scene.Id, shot.Id, imported.Id,
            ShotAssetUsage.Reference, 3, CancellationToken.None);
        await assets.RemoveAsync(project.Id, imported.Id, 4, CancellationToken.None);

        Assert.That(repository.Items[project.Id].Assets, Is.Empty);
        Assert.That(repository.Items[project.Id].FindShot(scene.Id, shot.Id).Assets, Is.Empty);
        Assert.That(storage.DeleteCount, Is.EqualTo(1));
    }

    [Test]
    public async Task DuplicateDetectionGroupsOnlyMatchingMediaKindAndVerifiedHash()
    {
        InMemoryProjectRepository repository = new();
        FakeMediaStorage storage = new();
        FixedTimeProvider clock = new(Now);
        ProductionProjectService projects = new(repository, clock);
        ProductionProject project = await projects.CreateAsync("Duplicate assets", "", CancellationToken.None);
        ProductionAssetService assets = new(repository, storage, clock);
        await assets.ImportAsync(project.Id, new MemoryStream([1, 2, 3]), "first.png",
            null, null, ShotAssetUsage.Reference, 1, CancellationToken.None);
        await assets.ImportAsync(project.Id, new MemoryStream([1, 2, 3]), "second.png",
            null, null, ShotAssetUsage.Reference, 2, CancellationToken.None);

        var groups = await assets.FindDuplicatesAsync(project.Id, CancellationToken.None);

        Assert.That(groups, Has.Count.EqualTo(1));
        Assert.That(groups[0], Has.Count.EqualTo(2));
        Assert.That(groups[0].Select(asset => asset.FileName), Is.EquivalentTo(new[] { "upload.png", "upload.png" }));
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
    public async Task VersionedProjectReadsExposeTheExactTokenRequiredForTheNextSave()
    {
        InMemoryProjectRepository repository = new();
        ProductionProjectService service = new(repository, new FixedTimeProvider(Now));
        ProductionProject created = await service.CreateAsync("Versioned", "", CancellationToken.None);

        ProductionProjectRecord initial = await service.GetVersionedAsync(created.Id, CancellationToken.None);
        Assert.That(initial.Version, Is.EqualTo(1));
        await service.RenameAsync(created.Id, "Updated", initial.Version, CancellationToken.None);

        ProductionProjectRecord updated = await service.GetVersionedAsync(created.Id, CancellationToken.None);
        Assert.That(updated.Version, Is.EqualTo(2));
        Assert.That(updated.Project.Name, Is.EqualTo("Updated"));
        Assert.That((await service.ListVersionedAsync(CancellationToken.None)).Single().Version, Is.EqualTo(2));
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
    [Test]
    public async Task SceneAndShotWorkspaceOperationsPersistOrderingMetadataAndProjectIsolation()
    {
        InMemoryProjectRepository repository = new();
        FixedTimeProvider clock = new(Now);
        ProductionProjectService projects = new(repository, clock);
        ProductionWorkspaceService workspace = new(repository, clock);
        ProductionProject alpha = await projects.CreateAsync("Alpha", "", CancellationToken.None);
        ProductionProject beta = await projects.CreateAsync("Beta", "", CancellationToken.None);

        ProductionScene opening = await workspace.AddSceneAsync(alpha.Id, "Opening", 1, CancellationToken.None);
        ProductionScene finale = await workspace.AddSceneAsync(alpha.Id, "Finale", 2, CancellationToken.None);
        ProductionShot wide = await workspace.AddShotAsync(alpha.Id, opening.Id, "Wide establishing", 3, CancellationToken.None);
        ProductionShot close = await workspace.AddShotAsync(alpha.Id, opening.Id, "Close-up", 4, CancellationToken.None);

        await workspace.UpdateSceneAsync(alpha.Id, opening.Id, "Opening sequence", "Exterior at dawn.", 5, CancellationToken.None);
        await workspace.MoveSceneAsync(alpha.Id, finale.Id, 0, 6, CancellationToken.None);
        await workspace.UpdateShotAsync(alpha.Id, opening.Id, wide.Id, "Hero wide", "Reveal the location.", "cinematic wide shot", "blurry, distorted", 12000, false, 7, CancellationToken.None);
        await workspace.MoveShotAsync(alpha.Id, opening.Id, close.Id, 0, 8, CancellationToken.None);
        await workspace.UpdateShotAsync(alpha.Id, opening.Id, wide.Id, null, null, null, null, null, true, 9, CancellationToken.None);
        await workspace.ArchiveShotAsync(alpha.Id, opening.Id, wide.Id, 10, CancellationToken.None);

        ProductionProjectRecord record = await projects.GetVersionedAsync(alpha.Id, CancellationToken.None);
        Assert.That(record.Version, Is.EqualTo(11));
        Assert.That(record.Project.Scenes[0].Id, Is.EqualTo(finale.Id));
        ProductionScene updatedScene = record.Project.FindScene(opening.Id);
        Assert.That(updatedScene.Name, Is.EqualTo("Opening sequence"));
        Assert.That(updatedScene.Description, Is.EqualTo("Exterior at dawn."));
        Assert.That(updatedScene.Shots[0].Id, Is.EqualTo(close.Id));
        ProductionShot updatedShot = record.Project.FindShot(opening.Id, wide.Id);
        Assert.That(updatedShot.Name, Is.EqualTo("Hero wide"));
        Assert.That(updatedShot.CreativeBrief, Is.EqualTo("Reveal the location."));
        Assert.That(updatedShot.Prompt, Is.EqualTo("cinematic wide shot"));
        Assert.That(updatedShot.NegativePrompt, Is.EqualTo("blurry, distorted"));
        Assert.That(updatedShot.DurationMilliseconds, Is.Null);
        Assert.That(updatedShot.Status, Is.EqualTo(ShotStatus.Archived));

        ProductionProjectRecord isolated = await projects.GetVersionedAsync(beta.Id, CancellationToken.None);
        Assert.That(isolated.Version, Is.EqualTo(1));
        Assert.That(isolated.Project.Scenes, Is.Empty);
    }

    [Test]
    public async Task SceneAndShotCommandsRejectForeignProjectOwnershipAndStaleVersions()
    {
        InMemoryProjectRepository repository = new();
        FixedTimeProvider clock = new(Now);
        ProductionProjectService projects = new(repository, clock);
        ProductionWorkspaceService workspace = new(repository, clock);
        ProductionProject owner = await projects.CreateAsync("Owner", "", CancellationToken.None);
        ProductionProject foreign = await projects.CreateAsync("Foreign", "", CancellationToken.None);
        ProductionScene foreignScene = await workspace.AddSceneAsync(foreign.Id, "Foreign scene", 1, CancellationToken.None);

        Assert.ThrowsAsync<ProductionConcurrencyException>(async () =>
        {
            await workspace.AddSceneAsync(owner.Id, "Stale scene", 0, CancellationToken.None);
        });
        Assert.ThrowsAsync<ProductionDomainException>(async () =>
        {
            await workspace.AddShotAsync(owner.Id, foreignScene.Id, "Cross-project shot", 1, CancellationToken.None);
        });
        ProductionProjectRecord ownerRecord = await projects.GetVersionedAsync(owner.Id, CancellationToken.None);
        Assert.That(ownerRecord.Project.Scenes, Is.Empty);
        Assert.That(ownerRecord.Version, Is.EqualTo(1));
    }


    [Test]
    public async Task GenerationServicePersistsVersionedJobAndRegistersShotOutputs()
    {
        InMemoryProjectRepository repository = new();
        ProductionProjectService projects = new(repository, new FixedTimeProvider(Now));
        ProductionGenerationService generation = new(repository, new FixedTimeProvider(Now));
        ProductionProject project = await projects.CreateAsync("Production", "", CancellationToken.None);
        ProductionScene scene = project.AddScene("Opening", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Hero shot", Now);
        // Persist the prepared hierarchy before starting a separately versioned generation operation.
        await repository.SaveAsync(project, 1, CancellationToken.None);

        ProductionGenerationJob job = await generation.CreateAsync(project.Id, "image", "cinematic sunrise",
            "blur", new Dictionary<string, string> { ["width"] = "1024" }, scene.Id, shot.Id, 2, CancellationToken.None);
        Assert.That(job.Status, Is.EqualTo(GenerationJobStatus.Queued));
        await generation.SetDispatchReferenceAsync(project.Id, job.Id, "backend-task-42", 3, CancellationToken.None);
        await generation.StartAsync(project.Id, job.Id, 4, CancellationToken.None);
        await generation.ReportProgressAsync(project.Id, job.Id, 45, 5, CancellationToken.None);

        ProductionAsset output = await generation.RegisterOutputAssetAsync(project.Id, AssetMediaKind.Image,
            "generated/jobs/backend-task-42/output-0", "hero.png", "image/png", "", job.Id, 6, CancellationToken.None);
        ProductionAsset inFlightRetry = await generation.RegisterOutputAssetAsync(project.Id, AssetMediaKind.Image,
            "generated/jobs/backend-task-42/output-0", "hero.png", "image/png", "", job.Id, 7, CancellationToken.None);
        Assert.That(inFlightRetry.Id, Is.EqualTo(output.Id));
        Assert.That(repository.Versions[project.Id], Is.EqualTo(7));
        await generation.CompleteAsync(project.Id, job.Id, [output.Id], 7, CancellationToken.None);

        // A backend retry after a lost acknowledgement must return the same asset,
        // including after completion, without incrementing the aggregate version.
        ProductionAsset retriedOutput = await generation.RegisterOutputAssetAsync(project.Id, AssetMediaKind.Image,
            "generated/jobs/backend-task-42/output-0", "hero.png", "image/png", "", job.Id, 8, CancellationToken.None);
        Assert.That(retriedOutput.Id, Is.EqualTo(output.Id));
        await generation.CompleteAsync(project.Id, job.Id, [output.Id, output.Id], 8, CancellationToken.None);
        Assert.That(repository.Versions[project.Id], Is.EqualTo(8));
        ProductionDomainException conflictingRetry = Assert.ThrowsAsync<ProductionDomainException>(async () =>
        {
            await generation.RegisterOutputAssetAsync(project.Id, AssetMediaKind.Image,
                "generated/jobs/backend-task-42/output-0", "different.png", "image/png", "", job.Id, 8, CancellationToken.None);
        });
        Assert.That(conflictingRetry.Code, Is.EqualTo("generation.output.idempotency_conflict"));

        ProductionProject persisted = await projects.GetAsync(project.Id, CancellationToken.None);
        ProductionGenerationJob completed = persisted.FindJob(job.Id);
        Assert.That(completed.Status, Is.EqualTo(GenerationJobStatus.Succeeded));
        Assert.That(completed.Progress, Is.EqualTo(100));
        Assert.That(completed.DispatchReference, Is.EqualTo("backend-task-42"));
        Assert.That(completed.OutputAssetIds, Is.EquivalentTo(new[] { output.Id }));
        Assert.That(persisted.Assets, Has.Count.EqualTo(1));
        Assert.That(persisted.FindShot(scene.Id, shot.Id).Assets, Has.Count.EqualTo(1));
        Assert.That(persisted.FindShot(scene.Id, shot.Id).Assets.Any(link =>
            link.AssetId == output.Id && link.Usage == ShotAssetUsage.Output), Is.True);
        Assert.That(repository.Versions[project.Id], Is.EqualTo(8));
    }

    [Test]
    public async Task GenerationOutputIngestionUsesStableIdentityAcrossRetriesAndCompletion()
    {
        InMemoryProjectRepository repository = new();
        ProductionProjectService projects = new(repository, new FixedTimeProvider(Now));
        ProductionGenerationService generation = new(repository, new FixedTimeProvider(Now));
        InMemoryProductionMediaStorage storage = new();
        ProductionGenerationOutputService outputs = new(storage, generation);

        ProductionProject project = await projects.CreateAsync("Generated media", "", CancellationToken.None);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        await repository.SaveAsync(project, 1, CancellationToken.None);
        ProductionGenerationJob job = await generation.CreateAsync(project.Id, "image", "prompt", "", null,
            scene.Id, shot.Id, 2, CancellationToken.None);
        await generation.SetDispatchReferenceAsync(project.Id, job.Id, "backend-task-99", 3, CancellationToken.None);
        await generation.StartAsync(project.Id, job.Id, 4, CancellationToken.None);

        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3];
        ProductionAsset first = await outputs.ImportOutputAsync(project.Id, job.Id, "backend-task-99/output-0",
            new MemoryStream(png), "render.png", 5, CancellationToken.None);
        ProductionAsset retry = await outputs.ImportOutputAsync(project.Id, job.Id, "backend-task-99/output-0",
            new MemoryStream(png), "render.png", 6, CancellationToken.None);

        Assert.That(retry.Id, Is.EqualTo(first.Id));
        Assert.That(repository.Versions[project.Id], Is.EqualTo(6));
        ProductionMediaStorageException changedRetry = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
        {
            await outputs.ImportOutputAsync(project.Id, job.Id, "backend-task-99/output-0",
                new MemoryStream([137, 80, 78, 71, 13, 10, 26, 10, 9, 9, 9]), "render.png", 6, CancellationToken.None);
        });
        Assert.That(changedRetry.Code, Is.EqualTo("media.storage.idempotency_conflict"));
        await generation.CompleteAsync(project.Id, job.Id, [first.Id], 6, CancellationToken.None);
        ProductionAsset lateRetry = await outputs.ImportOutputAsync(project.Id, job.Id, "backend-task-99/output-0",
            new MemoryStream(png), "render.png", 7, CancellationToken.None);

        Assert.That(lateRetry.Id, Is.EqualTo(first.Id));
        Assert.That(repository.Versions[project.Id], Is.EqualTo(7));
        ProductionProject persisted = await projects.GetAsync(project.Id, CancellationToken.None);
        Assert.That(persisted.Assets, Has.Count.EqualTo(1));
        Assert.That(persisted.FindShot(scene.Id, shot.Id).Assets, Has.Count.EqualTo(1));
        Assert.That(persisted.FindJob(job.Id).OutputAssetIds, Is.EquivalentTo(new[] { first.Id }));
    }

    [Test]
    public async Task MediaImportRejectsIncompleteShotAssociationBeforeWritingBytes()
    {
        InMemoryProjectRepository repository = new();
        ProductionProjectService projects = new(repository, new FixedTimeProvider(Now));
        ProductionProject project = await projects.CreateAsync("Media project", "", CancellationToken.None);
        ProductionScene scene = project.AddScene("Scene", Now);
        await repository.SaveAsync(project, 1, CancellationToken.None);
        FakeMediaStorage storage = new();
        ProductionAssetService assets = new(repository, storage, new FixedTimeProvider(Now));

        ProductionDomainException invalid = Assert.ThrowsAsync<ProductionDomainException>(async () =>
        {
            await assets.ImportAsync(project.Id, new MemoryStream([137, 80, 78, 71, 13, 10, 26, 10]),
                "reference.png", scene.Id, null, ShotAssetUsage.Reference, 2, CancellationToken.None);
        });

        Assert.That(invalid.Code, Is.EqualTo("asset.shot.association_incomplete"));
        Assert.That(storage.StoreCount, Is.Zero);
    }

    [Test]
    public async Task MediaImportPersistsProjectOwnedAssetAndAttachesItToTheRequestedShot()
    {
        InMemoryProjectRepository repository = new();
        ProductionProjectService projects = new(repository, new FixedTimeProvider(Now));
        ProductionProject project = await projects.CreateAsync("Media project", "", CancellationToken.None);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        await repository.SaveAsync(project, 1, CancellationToken.None);

        FakeMediaStorage storage = new();
        ProductionAssetService assets = new(repository, storage, new FixedTimeProvider(Now.AddMinutes(1)));
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2];
        ProductionAsset imported = await assets.ImportAsync(project.Id, new MemoryStream(png), "reference.png",
            scene.Id, shot.Id, ShotAssetUsage.Reference, 2, CancellationToken.None);

        Assert.That(imported.Origin, Is.EqualTo(AssetOrigin.Imported));
        Assert.That(imported.MediaKind, Is.EqualTo(AssetMediaKind.Image));
        Assert.That(imported.SourceGenerationJobId, Is.Null);
        Assert.That(repository.Versions[project.Id], Is.EqualTo(3));
        ProductionProject persisted = await projects.GetAsync(project.Id, CancellationToken.None);
        Assert.That(persisted.Assets, Has.Count.EqualTo(1));
        Assert.That(persisted.FindShot(scene.Id, shot.Id).Assets.Single().AssetId, Is.EqualTo(imported.Id));

        await using Stream read = await assets.OpenReadAsync(project.Id, imported.Id, CancellationToken.None);
        using MemoryStream copy = new();
        await read.CopyToAsync(copy);
        Assert.That(copy.ToArray(), Is.EqualTo(png));

        ProductionProject foreign = await projects.CreateAsync("Other project", "", CancellationToken.None);
        ProductionApplicationException isolated = Assert.ThrowsAsync<ProductionApplicationException>(async () =>
        {
            await assets.OpenReadAsync(foreign.Id, imported.Id, CancellationToken.None);
        });
        Assert.That(isolated.Code, Is.EqualTo("asset.not_found"));
    }



    [Test]
    public async Task GenerationHistoryQueryFiltersBySceneShotStatusAndTextWithStablePagination()
    {
        InMemoryProjectRepository repository = new();
        ProductionProject project = new(ProjectId.New(), "History", Now);
        ProductionScene opening = project.AddScene("Opening", Now);
        ProductionShot wide = project.AddShot(opening.Id, "Wide", Now);
        ProductionGenerationJob queued = project.CreateGenerationJob("comfyui", "sunrise wide shot", "blur",
            new Dictionary<string, string>(), Now, opening.Id, wide.Id);
        ProductionGenerationJob failed = project.CreateGenerationJob("comfyui", "night city", "noise",
            new Dictionary<string, string>(), Now.AddMinutes(1), opening.Id, wide.Id);
        project.StartGenerationJob(failed.Id, Now.AddMinutes(2));
        project.FailGenerationJob(failed.Id, "backend.timeout", "Backend timed out", Now.AddMinutes(3));
        await repository.AddAsync(project, CancellationToken.None);

        ProductionGenerationHistoryService history = new(repository);
        ProductionGenerationHistoryPage all = await history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(null, null, null, "", 0, 25), CancellationToken.None);
        Assert.That(all.Total, Is.EqualTo(2));
        Assert.That(all.Jobs[0].Id, Is.EqualTo(failed.Id));

        ProductionGenerationHistoryPage promptMatch = await history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(opening.Id, wide.Id, GenerationJobStatus.Queued, "SUNRISE", 0, 25),
            CancellationToken.None);
        Assert.That(promptMatch.Total, Is.EqualTo(1));
        Assert.That(promptMatch.Jobs[0].Id, Is.EqualTo(queued.Id));

        ProductionGenerationHistoryPage failureMatch = await history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(null, null, GenerationJobStatus.Failed, "timed out", 0, 25),
            CancellationToken.None);
        Assert.That(failureMatch.Total, Is.EqualTo(1));
        Assert.That(failureMatch.Jobs[0].Id, Is.EqualTo(failed.Id));

        ProductionGenerationHistoryPage firstPage = await history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(null, null, null, "", 0, 1), CancellationToken.None);
        ProductionGenerationHistoryPage secondPage = await history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(null, null, null, "", 1, 1), CancellationToken.None);
        Assert.That(firstPage.Jobs, Has.Count.EqualTo(1));
        Assert.That(secondPage.Jobs, Has.Count.EqualTo(1));
        Assert.That(firstPage.Jobs[0].Id, Is.Not.EqualTo(secondPage.Jobs[0].Id));
        Assert.That(firstPage.ProjectVersion, Is.EqualTo(1));
    }

    [Test]
    public async Task GenerationHistoryQueryCannotReadAnotherProjectsJobs()
    {
        InMemoryProjectRepository repository = new();
        ProductionProject first = new(ProjectId.New(), "First", Now);
        first.CreateGenerationJob("comfyui", "first prompt", "", new Dictionary<string, string>(), Now);
        ProductionProject second = new(ProjectId.New(), "Second", Now);
        second.CreateGenerationJob("comfyui", "secret prompt", "", new Dictionary<string, string>(), Now);
        await repository.AddAsync(first, CancellationToken.None);
        await repository.AddAsync(second, CancellationToken.None);

        ProductionGenerationHistoryService history = new(repository);
        ProductionGenerationHistoryPage result = await history.ListAsync(first.Id,
            new ProductionGenerationHistoryQuery(null, null, null, "secret", 0, 25), CancellationToken.None);
        Assert.That(result.Total, Is.Zero);
        Assert.That(result.Jobs, Is.Empty);
    }

    [Test]
    public async Task GenerationHistoryQueryRejectsInvalidPageBoundsAndLongSearches()
    {
        InMemoryProjectRepository repository = new();
        ProductionProject project = new(ProjectId.New(), "History", Now);
        await repository.AddAsync(project, CancellationToken.None);
        ProductionGenerationHistoryService history = new(repository);

        Assert.ThrowsAsync<ProductionDomainException>(() => history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(null, null, null, "", -1, 25), CancellationToken.None));
        Assert.ThrowsAsync<ProductionDomainException>(() => history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(null, null, null, "", 0, 101), CancellationToken.None));
        Assert.ThrowsAsync<ProductionDomainException>(() => history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(null, null, null, new string('x', 201), 0, 25), CancellationToken.None));
        Assert.ThrowsAsync<ProductionDomainException>(() => history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(default(SceneId), null, null, "", 0, 25), CancellationToken.None));
        Assert.ThrowsAsync<ProductionDomainException>(() => history.ListAsync(project.Id,
            new ProductionGenerationHistoryQuery(null, null, (GenerationJobStatus)999, "", 0, 25), CancellationToken.None));
    }

}
