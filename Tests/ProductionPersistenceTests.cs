using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteDB;
using NUnit.Framework;
using Studio.Production.Application;
using Studio.Production.Domain;
using Studio.Production.Persistence;

namespace Studio.Tests;

[TestFixture]
public sealed class ProductionPersistenceTests
{
    private string _dataDirectory;
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [SetUp]
    public void SetUp()
    {
        _dataDirectory = Path.Combine(Path.GetTempPath(), "pas-production-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_dataDirectory))
                Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Test]
    public async Task AggregateSurvivesRepositoryRestartWithAllStableIdsAndLifecycleState()
    {
        ProjectId projectId;
        SceneId sceneId;
        ShotId shotId;
        AssetId assetId;
        GenerationJobId jobId;
        GenerationJobId failedJobId;
        GenerationJobId cancelledJobId;
        GenerationJobId runningJobId;
        using (ProductionProjectRepository repository = new(_dataDirectory))
        {
            ProductionProject project = new(ProjectId.New(), "Feature Film", Now, "First production");
            projectId = project.Id;
            ProductionScene scene = project.AddScene("Opening", Now.AddMinutes(1));
            sceneId = scene.Id;
            project.UpdateSceneDescription(scene.Id, "Exterior at first light", Now.AddMinutes(2));
            ProductionShot shot = project.AddShot(scene.Id, "Wide establishing shot", Now.AddMinutes(2));
            shotId = shot.Id;
            project.UpdateShotBrief(scene.Id, shot.Id, "A quiet coastal town at dawn", Now.AddMinutes(3));
            project.UpdateShotPrompts(scene.Id, shot.Id, "Cinematic aerial view", "Low quality", Now.AddMinutes(4));
            project.SetShotDuration(scene.Id, shot.Id, 8500, Now.AddMinutes(5));

            ProductionAsset asset = new(AssetId.New(), project.Id, AssetMediaKind.Video, AssetOrigin.Generated,
                "projects/feature-film/assets/establishing.mp4", Now.AddMinutes(6), "establishing.mp4", "video/mp4",
                new string('a', 64));
            assetId = asset.Id;
            project.AddAsset(asset, Now.AddMinutes(6));
            project.AttachAssetToShot(scene.Id, shot.Id, asset.Id, ShotAssetUsage.Output, Now.AddMinutes(7));
            project.MarkShotReady(scene.Id, shot.Id, Now.AddMinutes(8));
            project.MarkShotGenerating(scene.Id, shot.Id, Now.AddMinutes(9));
            project.MarkShotGenerated(scene.Id, shot.Id, Now.AddMinutes(10));
            project.ApproveShot(scene.Id, shot.Id, Now.AddMinutes(11));
            project.MarkSceneComplete(scene.Id, Now.AddMinutes(12));

            ProductionGenerationJob job = project.CreateGenerationJob("video", shot.Prompt, shot.NegativePrompt,
                new System.Collections.Generic.Dictionary<string, string> { ["width"] = "1920", ["height"] = "1080", ["custom.parameter.$seed"] = "17" },
                Now.AddMinutes(13), scene.Id, shot.Id);
            jobId = job.Id;
            project.SetGenerationDispatchReference(job.Id, "remote-adapter-123", Now.AddMinutes(14));
            project.StartGenerationJob(job.Id, Now.AddMinutes(15));
            project.ReportGenerationProgress(job.Id, 64, Now.AddMinutes(16));
            project.CompleteGenerationJob(job.Id, new[] { asset.Id }, Now.AddMinutes(17));

            ProductionGenerationJob failedJob = project.CreateGenerationJob("image", "failed request", "", null, Now.AddMinutes(18));
            failedJobId = failedJob.Id;
            project.FailGenerationJob(failedJob.Id, "engine.unavailable", "The selected adapter is offline.", Now.AddMinutes(19));
            ProductionGenerationJob cancelledJob = project.CreateGenerationJob("video", "cancelled request", "", null, Now.AddMinutes(20));
            cancelledJobId = cancelledJob.Id;
            project.CancelGenerationJob(cancelledJob.Id, Now.AddMinutes(21));
            ProductionGenerationJob runningJob = project.CreateGenerationJob("video", "running request", "", null, Now.AddMinutes(22));
            runningJobId = runningJob.Id;
            project.StartGenerationJob(runningJob.Id, Now.AddMinutes(23));
            project.ReportGenerationProgress(runningJob.Id, 37, Now.AddMinutes(24));
            project.Activate(Now.AddMinutes(25));

            await repository.AddAsync(project, CancellationToken.None);
        }

        using ProductionProjectRepository reopened = new(_dataDirectory);
        ProductionProject restored = await reopened.GetAsync(projectId, CancellationToken.None);

        Assert.That(restored, Is.Not.Null);
        Assert.That(restored.Id, Is.EqualTo(projectId));
        Assert.That(restored.Status, Is.EqualTo(ProjectStatus.Active));
        Assert.That(restored.Scenes, Has.Count.EqualTo(1));
        Assert.That(restored.Assets, Has.Count.EqualTo(1));
        Assert.That(restored.GenerationJobs, Has.Count.EqualTo(4));
        ProductionScene restoredScene = restored.Scenes.Single();
        ProductionShot restoredShot = restoredScene.Shots.Single();
        ProductionGenerationJob restoredJob = restored.GenerationJobs.Single();

        Assert.That(restoredScene.Id, Is.EqualTo(sceneId));
        Assert.That(restoredScene.Status, Is.EqualTo(SceneStatus.Complete));
        Assert.That(restoredScene.Description, Is.EqualTo("Exterior at first light"));
        Assert.That(restoredShot.Id, Is.EqualTo(shotId));
        Assert.That(restoredShot.Status, Is.EqualTo(ShotStatus.Approved));
        Assert.That(restoredShot.CreativeBrief, Is.EqualTo("A quiet coastal town at dawn"));
        Assert.That(restoredShot.Prompt, Is.EqualTo("Cinematic aerial view"));
        Assert.That(restoredShot.DurationMilliseconds, Is.EqualTo(8500));
        Assert.That(restoredShot.Assets.Single().AssetId, Is.EqualTo(assetId));
        Assert.That(restored.Assets.Single().Id, Is.EqualTo(assetId));
        Assert.That(restoredJob.Id, Is.EqualTo(jobId));
        Assert.That(restoredJob.Status, Is.EqualTo(GenerationJobStatus.Succeeded));
        Assert.That(restoredJob.Progress, Is.EqualTo(100));
        Assert.That(restoredJob.DispatchReference, Is.EqualTo("remote-adapter-123"));
        Assert.That(restoredJob.Settings["width"], Is.EqualTo("1920"));
        Assert.That(restoredJob.Settings["custom.parameter.$seed"], Is.EqualTo("17"));
        Assert.That(restoredJob.OutputAssetIds, Is.EquivalentTo(new[] { assetId }));
        Assert.That(restoredJob.UpdatedUtc, Is.EqualTo(Now.AddMinutes(17)));
        Assert.That(restored.UpdatedUtc, Is.EqualTo(Now.AddMinutes(25)));
        Assert.That(restored.FindJob(failedJobId).Status, Is.EqualTo(GenerationJobStatus.Failed));
        Assert.That(restored.FindJob(failedJobId).ErrorCode, Is.EqualTo("engine.unavailable"));
        Assert.That(restored.FindJob(cancelledJobId).Status, Is.EqualTo(GenerationJobStatus.Cancelled));
        Assert.That(restored.FindJob(runningJobId).Status, Is.EqualTo(GenerationJobStatus.Running));
        Assert.That(restored.FindJob(runningJobId).Progress, Is.EqualTo(37));
    }

    [Test]
    public async Task GeneratedAssetRetainsSourceJobProvenanceAcrossRestart()
    {
        ProjectId projectId;
        GenerationJobId jobId;
        AssetId assetId;
        using (ProductionProjectRepository repository = new(_dataDirectory))
        {
            ProductionProject project = new(ProjectId.New(), "Generated outputs", Now);
            projectId = project.Id;
            ProductionScene scene = project.AddScene("Scene", Now);
            ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
            ProductionGenerationJob job = project.CreateGenerationJob("image", "prompt", "", null, Now, scene.Id, shot.Id);
            jobId = job.Id;
            project.StartGenerationJob(job.Id, Now.AddMinutes(1));
            ProductionAsset asset = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Generated,
                "generated/jobs/" + job.Id + "/output-0", Now.AddMinutes(2), "output.png", "image/png",
                sourceGenerationJobId: job.Id);
            assetId = asset.Id;
            project.AddAsset(asset, Now.AddMinutes(2));
            project.CompleteGenerationJob(job.Id, [asset.Id], Now.AddMinutes(3));
            await repository.AddAsync(project, CancellationToken.None);
        }

        using ProductionProjectRepository reopened = new(_dataDirectory);
        ProductionProject restored = await reopened.GetAsync(projectId, CancellationToken.None);
        Assert.That(restored.Assets.Single().Id, Is.EqualTo(assetId));
        Assert.That(restored.Assets.Single().SourceGenerationJobId, Is.EqualTo(jobId));
        Assert.That(restored.FindJob(jobId).OutputAssetIds, Is.EquivalentTo(new[] { assetId }));
    }

    [Test]
    public async Task ArchivedProjectAndNestedRecordsRemainArchivedAfterRestart()
    {
        ProjectId projectId;
        SceneId sceneId;
        ShotId shotId;
        using (ProductionProjectRepository repository = new(_dataDirectory))
        {
            ProductionProject project = new(ProjectId.New(), "Archived project", Now);
            projectId = project.Id;
            ProductionScene scene = project.AddScene("Archived scene", Now.AddMinutes(1));
            sceneId = scene.Id;
            ProductionShot shot = project.AddShot(scene.Id, "Archived shot", Now.AddMinutes(2));
            shotId = shot.Id;
            project.ArchiveScene(scene.Id, Now.AddMinutes(3));
            project.Archive(Now.AddMinutes(4));
            await repository.AddAsync(project, CancellationToken.None);
        }

        using ProductionProjectRepository reopened = new(_dataDirectory);
        ProductionProject restored = await reopened.GetAsync(projectId, CancellationToken.None);
        Assert.That(restored.Status, Is.EqualTo(ProjectStatus.Archived));
        Assert.That(restored.FindScene(sceneId).Status, Is.EqualTo(SceneStatus.Archived));
        Assert.That(restored.FindShot(sceneId, shotId).Status, Is.EqualTo(ShotStatus.Archived));
    }


    [Test]
    public async Task RestoreAfterRestartPreservesProjectSceneAndIndividuallyArchivedShotStates()
    {
        ProjectId projectId;
        SceneId completedSceneId;
        ShotId approvedShotId;
        ShotId postCompletionGeneratingShotId;
        SceneId activeSceneId;
        ShotId individuallyArchivedShotId;
        SceneId individuallyArchivedSceneId;
        ShotId nestedArchivedShotId;
        using (ProductionProjectRepository repository = new(_dataDirectory))
        {
            ProductionProject project = new(ProjectId.New(), "Restorable production", Now);
            projectId = project.Id;
            project.Activate(Now.AddMinutes(1));

            ProductionScene completedScene = project.AddScene("Completed scene", Now.AddMinutes(2));
            completedSceneId = completedScene.Id;
            ProductionShot approvedShot = project.AddShot(completedScene.Id, "Approved shot", Now.AddMinutes(3));
            approvedShotId = approvedShot.Id;
            project.MarkShotReady(completedScene.Id, approvedShot.Id, Now.AddMinutes(4));
            project.MarkShotGenerating(completedScene.Id, approvedShot.Id, Now.AddMinutes(5));
            project.MarkShotGenerated(completedScene.Id, approvedShot.Id, Now.AddMinutes(6));
            project.ApproveShot(completedScene.Id, approvedShot.Id, Now.AddMinutes(7));
            project.MarkSceneComplete(completedScene.Id, Now.AddMinutes(8));
            ProductionShot postCompletionGeneratingShot = project.AddShot(completedScene.Id, "Post-completion edit", Now.AddMinutes(9));
            postCompletionGeneratingShotId = postCompletionGeneratingShot.Id;
            project.MarkShotReady(completedScene.Id, postCompletionGeneratingShot.Id, Now.AddMinutes(10));
            project.MarkShotGenerating(completedScene.Id, postCompletionGeneratingShot.Id, Now.AddMinutes(11));

            ProductionScene activeScene = project.AddScene("Active scene", Now.AddMinutes(12));
            activeSceneId = activeScene.Id;
            ProductionShot individuallyArchivedShot = project.AddShot(activeScene.Id, "Previously archived shot", Now.AddMinutes(13));
            individuallyArchivedShotId = individuallyArchivedShot.Id;
            project.ArchiveShot(activeScene.Id, individuallyArchivedShot.Id, Now.AddMinutes(14));

            ProductionScene individuallyArchivedScene = project.AddScene("Previously archived scene", Now.AddMinutes(15));
            individuallyArchivedSceneId = individuallyArchivedScene.Id;
            ProductionShot nestedArchivedShot = project.AddShot(individuallyArchivedScene.Id, "Nested archived shot", Now.AddMinutes(16));
            nestedArchivedShotId = nestedArchivedShot.Id;
            project.ArchiveScene(individuallyArchivedScene.Id, Now.AddMinutes(17));

            project.Archive(Now.AddMinutes(18));
            await repository.AddAsync(project, CancellationToken.None);
        }

        using (ProductionProjectRepository reopened = new(_dataDirectory))
        {
            ProductionProjectRecord archived = await reopened.GetVersionedAsync(projectId, CancellationToken.None);
            Assert.That(archived.Project.Status, Is.EqualTo(ProjectStatus.Archived));
            Assert.That(archived.Project.CanRestore, Is.True);
            Assert.That(archived.Project.FindScene(completedSceneId).Status, Is.EqualTo(SceneStatus.Archived));
            Assert.That(archived.Project.FindShot(completedSceneId, approvedShotId).Status, Is.EqualTo(ShotStatus.Archived));

            archived.Project.Restore(Now.AddMinutes(15));
            await reopened.SaveAsync(archived.Project, archived.Version, CancellationToken.None);
        }

        using ProductionProjectRepository verified = new(_dataDirectory);
        ProductionProject restored = await verified.GetAsync(projectId, CancellationToken.None);
        Assert.That(restored.Status, Is.EqualTo(ProjectStatus.Active));
        Assert.That(restored.CanRestore, Is.False);
        Assert.That(restored.FindScene(completedSceneId).Status, Is.EqualTo(SceneStatus.Complete));
        Assert.That(restored.FindShot(completedSceneId, approvedShotId).Status, Is.EqualTo(ShotStatus.Approved));
        Assert.That(restored.FindShot(completedSceneId, postCompletionGeneratingShotId).Status, Is.EqualTo(ShotStatus.Generating));
        Assert.That(restored.FindShot(activeSceneId, individuallyArchivedShotId).Status, Is.EqualTo(ShotStatus.Archived));
        Assert.That(restored.FindScene(individuallyArchivedSceneId).Status, Is.EqualTo(SceneStatus.Archived));
        Assert.That(restored.FindShot(individuallyArchivedSceneId, nestedArchivedShotId).Status, Is.EqualTo(ShotStatus.Archived));
    }


    [Test]
    public async Task VersionOneArchivedRecordsMigrateWithoutInventingRestoreSnapshots()
    {
        string databasePath = Path.Combine(_dataDirectory, "Production", "production.db");
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath));
        ProjectId projectId = ProjectId.New();
        using (LiteDatabase database = new(databasePath))
        {
            database.GetCollection<BsonDocument>("_schema").Insert(new BsonDocument
            {
                ["_id"] = 1,
                ["Version"] = 1,
                ["AppliedUtc"] = Now.ToString("O")
            });
            database.GetCollection<BsonDocument>("projects").Insert(new BsonDocument
            {
                ["_id"] = projectId.ToString(),
                ["Version"] = 4,
                ["Name"] = "Legacy archived project",
                ["Description"] = "",
                ["Status"] = (int)ProjectStatus.Archived,
                ["CreatedUtc"] = Now.ToString("O"),
                ["UpdatedUtc"] = Now.AddMinutes(2).ToString("O"),
                ["Scenes"] = new BsonArray(),
                ["Assets"] = new BsonArray(),
                ["GenerationJobs"] = new BsonArray()
            });
        }

        using (ProductionProjectRepository migrated = new(_dataDirectory))
        {
            ProductionProjectRecord record = await migrated.GetVersionedAsync(projectId, CancellationToken.None);
            Assert.That(record.Version, Is.EqualTo(4));
            Assert.That(record.Project.Status, Is.EqualTo(ProjectStatus.Archived));
            Assert.That(record.Project.CanRestore, Is.False);
            ProductionDomainException error = Assert.Throws<ProductionDomainException>(() => record.Project.Restore(Now.AddMinutes(3)));
            Assert.That(error.Code, Is.EqualTo("project.restore.unavailable"));
        }

        using LiteDatabase verify = new(databasePath);
        Assert.That(verify.GetCollection<BsonDocument>("_schema").FindById(1)["Version"].AsInt32,
            Is.EqualTo(ProductionProjectRepository.CurrentSchemaVersion));
        Assert.That(verify.GetCollection<BsonDocument>("projects").FindById(projectId.ToString())["Status"].AsInt32,
            Is.EqualTo((int)ProjectStatus.Archived));
    }

    [Test]
    public async Task SaveUsesOptimisticConcurrencyAndDoesNotOverwriteNewerAggregate()
    {
        using ProductionProjectRepository repository = new(_dataDirectory);
        ProductionProject initial = new(ProjectId.New(), "Original", Now);
        await repository.AddAsync(initial, CancellationToken.None);
        ProductionProjectRecord firstRecord = await repository.GetVersionedAsync(initial.Id, CancellationToken.None);
        ProductionProjectRecord staleRecord = await repository.GetVersionedAsync(initial.Id, CancellationToken.None);
        ProductionProject firstWriter = firstRecord.Project;
        ProductionProject staleWriter = staleRecord.Project;
        Assert.That(firstRecord.Version, Is.EqualTo(1));
        Assert.That(staleRecord.Version, Is.EqualTo(1));

        firstWriter.Rename("First writer", Now.AddMinutes(1));
        await repository.SaveAsync(firstWriter, firstRecord.Version, CancellationToken.None);
        staleWriter.Rename("Stale writer", Now.AddMinutes(2));

        ProductionConcurrencyException error = Assert.ThrowsAsync<ProductionConcurrencyException>(
            async () => await repository.SaveAsync(staleWriter, staleRecord.Version, CancellationToken.None));
        ProductionProject persisted = await repository.GetAsync(initial.Id, CancellationToken.None);

        Assert.That(error.Message, Does.Contain("version 2"));
        Assert.That(persisted.Name, Is.EqualTo("First writer"));
        Assert.That((await repository.GetVersionedAsync(initial.Id, CancellationToken.None)).Version, Is.EqualTo(2));
    }

    [Test]
    public async Task MultipleProjectsRemainIndependentAndListByRecentUpdate()
    {
        using ProductionProjectRepository repository = new(_dataDirectory);
        ProductionProject first = new(ProjectId.New(), "Alpha", Now);
        ProductionProject second = new(ProjectId.New(), "Beta", Now.AddMinutes(1));
        await repository.AddAsync(first, CancellationToken.None);
        await repository.AddAsync(second, CancellationToken.None);

        ProductionProject loadedFirst = await repository.GetAsync(first.Id, CancellationToken.None);
        loadedFirst.AddScene("Only in Alpha", Now.AddMinutes(5));
        await repository.SaveAsync(loadedFirst, 1, CancellationToken.None);

        System.Collections.Generic.IReadOnlyList<ProductionProjectRecord> listed = await repository.ListVersionedAsync(CancellationToken.None);
        Assert.That(listed.Select(item => item.Project.Id), Is.EqualTo(new[] { first.Id, second.Id }));
        Assert.That(listed.Select(item => item.Version), Is.EqualTo(new long[] { 2, 1 }));
        Assert.That((await repository.GetAsync(second.Id, CancellationToken.None)).Scenes, Is.Empty);
        Assert.That((await repository.GetAsync(first.Id, CancellationToken.None)).Scenes, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DuplicateProjectIdsAreRejectedWithoutReplacingStoredRecord()
    {
        using ProductionProjectRepository repository = new(_dataDirectory);
        ProductionProject first = new(ProjectId.New(), "First", Now);
        await repository.AddAsync(first, CancellationToken.None);
        ProductionProject duplicate = new(first.Id, "Duplicate", Now.AddMinutes(1));

        ProductionApplicationException error = Assert.ThrowsAsync<ProductionApplicationException>(
            async () => await repository.AddAsync(duplicate, CancellationToken.None));
        Assert.That(error.Code, Is.EqualTo("project.duplicate"));
        Assert.That((await repository.GetAsync(first.Id, CancellationToken.None)).Name, Is.EqualTo("First"));
    }

    [Test]
    public async Task EmptySchemaMigratesToCurrentVersionWithoutTouchingProjectData()
    {
        string databasePath = Path.Combine(_dataDirectory, "Production", "production.db");
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath));
        using (LiteDatabase database = new(databasePath))
        {
            database.GetCollection<BsonDocument>("_schema").Insert(new BsonDocument
            {
                ["_id"] = 1,
                ["Version"] = 0,
                ["AppliedUtc"] = ""
            });
        }

        using (ProductionProjectRepository repository = new(_dataDirectory))
        {
            Assert.That(await repository.ListAsync(CancellationToken.None), Is.Empty);
        }
        using LiteDatabase verify = new(databasePath);
        BsonDocument schema = verify.GetCollection<BsonDocument>("_schema").FindById(1);
        Assert.That(schema["Version"].AsInt32, Is.EqualTo(ProductionProjectRepository.CurrentSchemaVersion));
    }

    [Test]
    public void NewerUnknownSchemaIsRejectedWithActionableCode()
    {
        string databasePath = Path.Combine(_dataDirectory, "Production", "production.db");
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath));
        using (LiteDatabase database = new(databasePath))
        {
            database.GetCollection<BsonDocument>("_schema").Insert(new BsonDocument
            {
                ["_id"] = 1,
                ["Version"] = ProductionProjectRepository.CurrentSchemaVersion + 1,
                ["AppliedUtc"] = ""
            });
        }

        ProductionPersistenceException error = Assert.Throws<ProductionPersistenceException>(
            () => new ProductionProjectRepository(_dataDirectory));
        Assert.That(error.Code, Is.EqualTo("persistence.schema_newer"));
    }

    [Test]
    public void CancellationIsCheckedBeforeDatabaseAccess()
    {
        using ProductionProjectRepository repository = new(_dataDirectory);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(
            async () => await repository.ListAsync(cancellation.Token));
    }

    [Test]
    public async Task StartupRecoveryCompletesDurableOutputsAndFailsJobsInterruptedBeforeOutput()
    {
        ProjectId projectId;
        GenerationJobId queuedId;
        GenerationJobId interruptedId;
        GenerationJobId recoverableId;
        ShotId shotId;
        using (ProductionProjectRepository repository = new(_dataDirectory))
        {
            ProductionProject project = new(ProjectId.New(), "Interrupted production", Now);
            projectId = project.Id;
            ProductionScene scene = project.AddScene("Scene", Now);
            ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
            shotId = shot.Id;

            ProductionGenerationJob queued = project.CreateGenerationJob("comfyui", "queued", "", null, Now, scene.Id, shot.Id);
            queuedId = queued.Id;
            ProductionGenerationJob interrupted = project.CreateGenerationJob("comfyui", "interrupted", "", null, Now, scene.Id, shot.Id);
            interruptedId = interrupted.Id;
            project.SetGenerationDispatchReference(interrupted.Id, "dispatch-interrupted", Now);
            project.StartGenerationJob(interrupted.Id, Now);

            ProductionGenerationJob recoverable = project.CreateGenerationJob("comfyui", "output stored", "", null, Now, scene.Id, shot.Id);
            recoverableId = recoverable.Id;
            project.SetGenerationDispatchReference(recoverable.Id, "dispatch-output-stored", Now);
            project.StartGenerationJob(recoverable.Id, Now);
            project.ReportGenerationProgress(recoverable.Id, 82, Now);
            ProductionAsset output = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Generated,
                "media/recovery-output.png", Now, "recovery-output.png", "image/png", new string('a', 64), recoverable.Id);
            project.AddAsset(output, Now);

            await repository.AddAsync(project, CancellationToken.None);
        }

        using ProductionProjectRepository reopened = new(_dataDirectory);
        ProductionGenerationService generation = new(reopened, new FixedRecoveryTimeProvider(Now.AddMinutes(1)));
        ProductionGenerationRecoveryService recovery = new(reopened, generation);

        ProductionGenerationRecoveryResult result = await recovery.RecoverInterruptedJobsAsync(CancellationToken.None);
        Assert.That(result.RecoveredOutputs, Is.EqualTo(1));
        Assert.That(result.FailedInterruptedJobs, Is.EqualTo(2));

        ProductionProject restored = await reopened.GetAsync(projectId, CancellationToken.None);
        Assert.That(restored.FindJob(queuedId).Status, Is.EqualTo(GenerationJobStatus.Failed));
        Assert.That(restored.FindJob(queuedId).ErrorCode, Is.EqualTo("generation.interrupted"));
        Assert.That(restored.FindJob(interruptedId).Status, Is.EqualTo(GenerationJobStatus.Failed));
        Assert.That(restored.FindJob(recoverableId).Status, Is.EqualTo(GenerationJobStatus.Succeeded));
        Assert.That(restored.FindJob(recoverableId).OutputAssetIds, Has.Count.EqualTo(1));
        Assert.That(restored.FindShot(restored.Scenes.Single().Id, shotId).Assets, Has.Count.EqualTo(1));

        ProductionGenerationRecoveryResult secondPass = await recovery.RecoverInterruptedJobsAsync(CancellationToken.None);
        Assert.That(secondPass.RecoveredOutputs, Is.Zero);
        Assert.That(secondPass.FailedInterruptedJobs, Is.Zero);
    }

    private sealed class FixedRecoveryTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
