using System;
using System.Collections.Generic;
using NUnit.Framework;
using Studio.Production.Domain;

namespace Studio.Tests;

/// <summary>Verifies production aggregate ownership, ordering and lifecycle invariants.</summary>
[TestFixture]
public class ProductionDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void ProjectOwnsOrderedScenesAndScenesOwnOrderedShots()
    {
        ProductionProject project = new(ProjectId.New(), "Feature Film", Now);
        ProductionScene first = project.AddScene("Opening", Now);
        ProductionScene second = project.AddScene("Finale", Now);
        ProductionShot establishing = project.AddShot(first.Id, "Establishing", Now);
        ProductionShot closeup = project.AddShot(first.Id, "Close-up", Now);

        project.MoveScene(second.Id, 0, Now);
        project.MoveShot(first.Id, closeup.Id, 0, Now);

        Assert.That(project.Scenes[0].Id, Is.EqualTo(second.Id));
        Assert.That(project.Scenes[1].Order, Is.EqualTo(1));
        Assert.That(first.Shots[0].Id, Is.EqualTo(closeup.Id));
        Assert.That(first.Shots[1].Order, Is.EqualTo(1));
        Assert.That(establishing.SceneId, Is.EqualTo(first.Id));
    }

    [Test]
    public void ProjectRejectsCrossProjectAssetsAndAllowsReuseWithinProject()
    {
        ProductionProject project = new(ProjectId.New(), "Project A", Now);
        ProductionProject other = new(ProjectId.New(), "Project B", Now);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot first = project.AddShot(scene.Id, "Shot A", Now);
        ProductionShot second = project.AddShot(scene.Id, "Shot B", Now);
        ProductionAsset asset = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported, "asset/object/1", Now);

        project.AddAsset(asset, Now);
        project.AttachAssetToShot(scene.Id, first.Id, asset.Id, ShotAssetUsage.Reference, Now);
        project.AttachAssetToShot(scene.Id, second.Id, asset.Id, ShotAssetUsage.Reference, Now);

        Assert.That(first.Assets[0].AssetId, Is.EqualTo(asset.Id));
        Assert.That(second.Assets[0].AssetId, Is.EqualTo(asset.Id));
        Assert.Throws<ProductionDomainException>(() => other.AddAsset(asset, Now));
        ProductionAsset foreign = new(AssetId.New(), other.Id, AssetMediaKind.Video, AssetOrigin.Imported, "asset/object/2", Now);
        other.AddAsset(foreign, Now);
        Assert.Throws<ProductionDomainException>(() => project.AttachAssetToShot(scene.Id, first.Id, foreign.Id, ShotAssetUsage.Source, Now));
    }

    [Test]
    public void AssetRemovalRejectsShotAndGenerationReferencesButAllowsUnusedAssets()
    {
        ProductionProject project = new(ProjectId.New(), "Asset lifecycle", Now);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        ProductionAsset referenced = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported,
            "media/referenced.png", Now);
        ProductionAsset unused = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported,
            "media/unused.png", Now);
        project.AddAsset(referenced, Now);
        project.AddAsset(unused, Now);
        project.AttachAssetToShot(scene.Id, shot.Id, referenced.Id, ShotAssetUsage.Reference, Now);

        ProductionDomainException inUse = Assert.Throws<ProductionDomainException>(() => project.RemoveAsset(referenced.Id, Now.AddMinutes(1)));
        Assert.That(inUse.Code, Is.EqualTo("project.asset.in_use"));
        Assert.That(project.Assets, Has.Count.EqualTo(2));

        ProductionAsset removed = project.RemoveAsset(unused.Id, Now.AddMinutes(2));
        Assert.That(removed.Id, Is.EqualTo(unused.Id));
        Assert.That(project.Assets, Has.Count.EqualTo(1));
        Assert.That(project.Assets[0].Id, Is.EqualTo(referenced.Id));
    }

    [Test]
    public void GenerationOutputsRemainRetainedByImmutableHistory()
    {
        ProductionProject project = new(ProjectId.New(), "History retention", Now);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        ProductionGenerationJob job = project.CreateGenerationJob("image", "prompt", "", null, Now, scene.Id, shot.Id);
        project.StartGenerationJob(job.Id, Now.AddMinutes(1));
        ProductionAsset output = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Generated,
            "media/generated.png", Now, sourceGenerationJobId: job.Id);
        project.AddAsset(output, Now.AddMinutes(2));
        ProductionDomainException pendingOutput = Assert.Throws<ProductionDomainException>(() => project.RemoveAsset(output.Id, Now.AddMinutes(3)));
        Assert.That(pendingOutput.Code, Is.EqualTo("project.asset.in_use"));
        project.CompleteGenerationJob(job.Id, [output.Id], Now.AddMinutes(4));

        ProductionDomainException inUse = Assert.Throws<ProductionDomainException>(() => project.RemoveAsset(output.Id, Now.AddMinutes(5)));
        Assert.That(inUse.Code, Is.EqualTo("project.asset.in_use"));
        Assert.That(project.Assets, Has.Count.EqualTo(1));
    }

    [Test]
    public void ArchivedAggregatesRejectMutations()
    {
        ProductionProject project = new(ProjectId.New(), "Archive me", Now);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        project.Archive(Now);

        Assert.Throws<ProductionDomainException>(() => project.AddScene("Late scene", Now));
        Assert.That(scene.Status, Is.EqualTo(SceneStatus.Archived));
        Assert.That(shot.Status, Is.EqualTo(ShotStatus.Archived));
    }

    [Test]
    public void ShotLifecycleRejectsInvalidTransitionsAndAllowsApprovalFlow()
    {
        ProductionProject project = new(ProjectId.New(), "Project", Now);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        Assert.Throws<ProductionDomainException>(() => project.ApproveShot(scene.Id, shot.Id, Now));
        project.MarkShotReady(scene.Id, shot.Id, Now);
        project.MarkShotGenerating(scene.Id, shot.Id, Now);
        project.MarkShotGenerated(scene.Id, shot.Id, Now);
        project.ApproveShot(scene.Id, shot.Id, Now);
        Assert.That(shot.Status, Is.EqualTo(ShotStatus.Approved));
        project.RejectShot(scene.Id, shot.Id, Now);
        Assert.That(shot.Status, Is.EqualTo(ShotStatus.Rejected));
    }

    [Test]
    public void GenerationLifecycleTracksMonotonicProgressAndProjectOwnedOutputs()
    {
        ProductionProject project = new(ProjectId.New(), "Generation", Now);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        ProductionGenerationJob job = project.CreateGenerationJob("image", "prompt", "negative", new Dictionary<string, string> { ["width"] = "1024" }, Now, scene.Id, shot.Id);
        project.StartGenerationJob(job.Id, Now.AddMinutes(1));
        project.ReportGenerationProgress(job.Id, 35, Now.AddMinutes(2));
        Assert.Throws<ProductionDomainException>(() => project.ReportGenerationProgress(job.Id, 20, Now.AddMinutes(3)));

        ProductionAsset output = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Generated, "generated/output-1", Now, sourceGenerationJobId: job.Id);
        project.AddAsset(output, Now.AddMinutes(3));
        project.CompleteGenerationJob(job.Id, [output.Id], Now.AddMinutes(4));

        Assert.That(job.Status, Is.EqualTo(GenerationJobStatus.Succeeded));
        Assert.That(job.Progress, Is.EqualTo(100));
        Assert.That(job.OutputAssetIds, Is.EquivalentTo(new[] { output.Id }));
        Assert.That(shot.Assets, Has.Count.EqualTo(1));
        Assert.That(shot.Assets[0].AssetId, Is.EqualTo(output.Id));
        Assert.That(shot.Assets[0].Usage, Is.EqualTo(ShotAssetUsage.Output));
        Assert.Throws<ProductionDomainException>(() => project.CompleteGenerationJob(job.Id, [AssetId.New()], Now.AddMinutes(5)));
    }

    [Test]
    public void ProjectCannotArchiveWhileGenerationIsActiveAndSceneCompletionRequiresFinishedShots()
    {
        ProductionProject project = new(ProjectId.New(), "Lifecycle", Now);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        ProductionGenerationJob job = project.CreateGenerationJob("engine", "prompt", "", null, Now, scene.Id, shot.Id);
        project.StartGenerationJob(job.Id, Now.AddMinutes(1));

        Assert.Throws<ProductionDomainException>(() => project.Archive(Now.AddMinutes(2)));
        project.CancelGenerationJob(job.Id, Now.AddMinutes(3));
        Assert.Throws<ProductionDomainException>(() => project.MarkSceneComplete(scene.Id, Now));
        project.MarkShotReady(scene.Id, shot.Id, Now);
        project.MarkShotGenerating(scene.Id, shot.Id, Now);
        project.MarkShotGenerated(scene.Id, shot.Id, Now);
        project.MarkSceneComplete(scene.Id, Now);
        Assert.That(scene.Status, Is.EqualTo(SceneStatus.Complete));
        project.Archive(Now.AddMinutes(4));
        Assert.That(project.Status, Is.EqualTo(ProjectStatus.Archived));
    }

    [Test]
    public void ProjectAndAssetInputsAreValidated()
    {
        Assert.Throws<ProductionDomainException>(() => new ProductionProject(default, "Invalid", Now));
        Assert.Throws<ProductionDomainException>(() => new ProductionProject(ProjectId.New(), " ", Now));
        Assert.Throws<ProductionDomainException>(() => new ProductionAsset(AssetId.New(), ProjectId.New(), AssetMediaKind.Image, AssetOrigin.Imported, "key", Now, sha256: "not-a-hash"));
        ProductionProject project = new(ProjectId.New(), "Valid", Now);
        Assert.Throws<ProductionDomainException>(() => project.AddScene(" ", Now));
        ProductionScene scene = project.AddScene("Scene", Now);
        Assert.Throws<ProductionDomainException>(() => project.AddShot(scene.Id, " ", Now));
    }

    [Test]
    public void GenerationJobsCannotReferenceForeignScenesOrShots()
    {
        ProductionProject project = new(ProjectId.New(), "Owner", Now);
        ProductionProject foreign = new(ProjectId.New(), "Foreign", Now);
        ProductionScene foreignScene = foreign.AddScene("Scene", Now);
        ProductionShot foreignShot = foreign.AddShot(foreignScene.Id, "Shot", Now);

        Assert.Throws<ProductionDomainException>(() => project.CreateGenerationJob("image", "", "", null, Now, foreignScene.Id));
        Assert.Throws<ProductionDomainException>(() => project.CreateGenerationJob("image", "", "", null, Now, foreignScene.Id, foreignShot.Id));
        Assert.Throws<ProductionDomainException>(() => project.CreateGenerationJob("image", "", "", null, Now, shotId: foreignShot.Id));
    }
    [Test]
    public void ArchivedScenesAndShotsCannotBeReordered()
    {
        ProductionProject project = new(ProjectId.New(), "Ordering", Now);
        ProductionScene first = project.AddScene("First", Now);
        ProductionScene second = project.AddScene("Second", Now);
        ProductionShot active = project.AddShot(first.Id, "Active shot", Now);
        ProductionShot archived = project.AddShot(first.Id, "Archived shot", Now);
        project.ArchiveShot(first.Id, archived.Id, Now);

        Assert.Throws<ProductionDomainException>(() => project.MoveShot(first.Id, archived.Id, 0, Now));
        Assert.That(first.Shots[0].Id, Is.EqualTo(active.Id));
        project.ArchiveScene(second.Id, Now);
        Assert.Throws<ProductionDomainException>(() => project.MoveScene(second.Id, 0, Now));
        Assert.That(project.Scenes[0].Id, Is.EqualTo(first.Id));
    }

    [Test]
    public void SceneAndShotCannotBeArchivedWhileTheirGenerationJobsAreActive()
    {
        ProductionProject project = new(ProjectId.New(), "Active generation", Now);
        ProductionScene scene = project.AddScene("Scene", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", Now);
        ProductionGenerationJob job = project.CreateGenerationJob("image", "prompt", "", null, Now, scene.Id, shot.Id);
        project.StartGenerationJob(job.Id, Now.AddMinutes(1));

        ProductionDomainException shotError = Assert.Throws<ProductionDomainException>(() => project.ArchiveShot(scene.Id, shot.Id, Now.AddMinutes(2)));
        Assert.That(shotError.Code, Is.EqualTo("shot.generation.active"));
        ProductionDomainException sceneError = Assert.Throws<ProductionDomainException>(() => project.ArchiveScene(scene.Id, Now.AddMinutes(2)));
        Assert.That(sceneError.Code, Is.EqualTo("scene.generation.active"));

        project.CancelGenerationJob(job.Id, Now.AddMinutes(3));
        project.ArchiveShot(scene.Id, shot.Id, Now.AddMinutes(4));
        project.ArchiveScene(scene.Id, Now.AddMinutes(5));
        Assert.That(scene.Status, Is.EqualTo(SceneStatus.Archived));
        Assert.That(shot.Status, Is.EqualTo(ShotStatus.Archived));
    }

}
