using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Studio.Production.Application;
using Studio.Production.Domain;
using Studio.Production.Persistence;

namespace Studio.Tests;

[TestFixture]
public sealed class ProductionArchiveTests
{
    private string _sourceDirectory;
    private string _destinationDirectory;
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] ReferencePng = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4];
    private static readonly byte[] OutputPng = [137, 80, 78, 71, 13, 10, 26, 10, 9, 8, 7, 6];

    [SetUp]
    public void SetUp()
    {
        string root = Path.Combine(Path.GetTempPath(), "pas-archive-tests", Guid.NewGuid().ToString("N"));
        _sourceDirectory = Path.Combine(root, "source");
        _destinationDirectory = Path.Combine(root, "destination");
        Directory.CreateDirectory(_sourceDirectory);
        Directory.CreateDirectory(_destinationDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        string root = Directory.GetParent(_sourceDirectory).FullName;
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    [Test]
    public async Task ExportAndImportPreserveCompleteProductionAndMediaAcrossIndependentInstallations()
    {
        ProjectId projectId;
        SceneId sceneId;
        ShotId shotId;
        AssetId referenceId;
        AssetId outputId;
        GenerationJobId jobId;
        using (ProductionProjectRepository sourceRepository = new(_sourceDirectory))
        {
            FileProductionMediaStorage sourceStorage = new(_sourceDirectory);
            StoredProductionMedia referenceBytes = await sourceStorage.StoreAsync(new MemoryStream(ReferencePng), "location-reference.png", CancellationToken.None);
            StoredProductionMedia outputBytes = await sourceStorage.StoreAsync(new MemoryStream(OutputPng), "hero-output.png", CancellationToken.None);

            ProductionProject project = new(ProjectId.New(), "Feature production", Now, "Portable project package");
            projectId = project.Id;
            ProductionScene scene = project.AddScene("Opening sequence", Now.AddMinutes(1));
            sceneId = scene.Id;
            project.UpdateSceneDescription(scene.Id, "A quiet exterior at dawn.", Now.AddMinutes(2));
            ProductionShot shot = project.AddShot(scene.Id, "Establishing shot", Now.AddMinutes(3));
            shotId = shot.Id;
            project.UpdateShotBrief(scene.Id, shot.Id, "Introduce the coastal town.", Now.AddMinutes(4));
            project.UpdateShotPrompts(scene.Id, shot.Id, "Cinematic aerial establishing shot", "low quality, artifacts", Now.AddMinutes(5));
            project.SetShotDuration(scene.Id, shot.Id, 8500, Now.AddMinutes(6));

            ProductionAsset reference = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported,
                referenceBytes.StorageKey, Now.AddMinutes(7), referenceBytes.FileName, referenceBytes.MediaType, referenceBytes.Sha256);
            referenceId = reference.Id;
            project.AddAsset(reference, Now.AddMinutes(7));
            project.AttachAssetToShot(scene.Id, shot.Id, reference.Id, ShotAssetUsage.Reference, Now.AddMinutes(8));

            ProductionGenerationJob job = project.CreateGenerationJob("image", shot.Prompt, shot.NegativePrompt,
                new System.Collections.Generic.Dictionary<string, string> { ["width"] = "1024", ["height"] = "1024", ["seed"] = "42" },
                Now.AddMinutes(9), scene.Id, shot.Id);
            jobId = job.Id;
            project.SetGenerationDispatchReference(job.Id, "backend-request-17", Now.AddMinutes(10));
            project.StartGenerationJob(job.Id, Now.AddMinutes(11));
            project.ReportGenerationProgress(job.Id, 72, Now.AddMinutes(12));

            ProductionAsset output = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Generated,
                outputBytes.StorageKey, Now.AddMinutes(13), outputBytes.FileName, outputBytes.MediaType, outputBytes.Sha256, job.Id);
            outputId = output.Id;
            project.AddAsset(output, Now.AddMinutes(13));
            project.CompleteGenerationJob(job.Id, [output.Id], Now.AddMinutes(14));
            project.Activate(Now.AddMinutes(15));
            await sourceRepository.AddAsync(project, CancellationToken.None);

            ProductionArchiveService exporter = new(sourceRepository, sourceStorage);
            using MemoryStream archive = new();
            await exporter.ExportAsync(project.Id, archive, CancellationToken.None);
            Assert.That(archive.Length, Is.GreaterThan(ReferencePng.Length + OutputPng.Length));

            ProductionProjectRecord imported;
            using (ProductionProjectRepository destinationRepository = new(_destinationDirectory))
            {
                FileProductionMediaStorage destinationStorage = new(_destinationDirectory);
                ProductionArchiveService importer = new(destinationRepository, destinationStorage);
                archive.Position = 0;
                imported = await importer.ImportAsync(archive, CancellationToken.None);

            Assert.That(imported.Version, Is.EqualTo(1));
            Assert.That(imported.Project.Id, Is.EqualTo(projectId));
            Assert.That(imported.Project.Name, Is.EqualTo("Feature production"));
            Assert.That(imported.Project.Status, Is.EqualTo(ProjectStatus.Active));
            ProductionScene importedScene = imported.Project.Scenes.Single();
            ProductionShot importedShot = importedScene.Shots.Single();
            Assert.That(importedScene.Id, Is.EqualTo(sceneId));
            Assert.That(importedScene.Description, Is.EqualTo("A quiet exterior at dawn."));
            Assert.That(importedShot.Id, Is.EqualTo(shotId));
            Assert.That(importedShot.CreativeBrief, Is.EqualTo("Introduce the coastal town."));
            Assert.That(importedShot.Prompt, Is.EqualTo("Cinematic aerial establishing shot"));
            Assert.That(importedShot.NegativePrompt, Is.EqualTo("low quality, artifacts"));
            Assert.That(importedShot.DurationMilliseconds, Is.EqualTo(8500));
            Assert.That(importedShot.Assets.Select(link => link.AssetId), Is.EquivalentTo(new[] { referenceId, outputId }));
            Assert.That(imported.Project.Assets.Select(asset => asset.Id), Is.EquivalentTo(new[] { referenceId, outputId }));

            ProductionGenerationJob importedJob = imported.Project.FindJob(jobId);
            Assert.That(importedJob.Status, Is.EqualTo(GenerationJobStatus.Succeeded));
            Assert.That(importedJob.DispatchReference, Is.EqualTo("backend-request-17"));
            Assert.That(importedJob.Settings["seed"], Is.EqualTo("42"));
            Assert.That(importedJob.OutputAssetIds, Is.EquivalentTo(new[] { outputId }));
            Assert.That(imported.Project.Assets.Single(asset => asset.Id == outputId).SourceGenerationJobId, Is.EqualTo(jobId));

            foreach ((AssetId id, byte[] expected) in new[] { (referenceId, ReferencePng), (outputId, OutputPng) })
            {
                ProductionAsset asset = imported.Project.Assets.Single(item => item.Id == id);
                await using Stream content = await destinationStorage.OpenReadAsync(asset.StorageKey, CancellationToken.None);
                using MemoryStream copy = new();
                await content.CopyToAsync(copy);
                Assert.That(copy.ToArray(), Is.EqualTo(expected));
            }

            }
            using (ProductionProjectRepository restarted = new(_destinationDirectory))
            {
                ProductionProject restoredAfterRestart = await restarted.GetAsync(projectId, CancellationToken.None);
                Assert.That(restoredAfterRestart.FindJob(jobId).OutputAssetIds, Is.EquivalentTo(new[] { outputId }));
                Assert.That(restoredAfterRestart.FindShot(sceneId, shotId).Assets, Has.Count.EqualTo(2));
            }
        }
    }

    [Test]
    public async Task ImportRejectsTamperedMediaAndRollsBackEveryStoredFile()
    {
        using ProductionProjectRepository sourceRepository = new(_sourceDirectory);
        FileProductionMediaStorage sourceStorage = new(_sourceDirectory);
        StoredProductionMedia media = await sourceStorage.StoreAsync(new MemoryStream(ReferencePng), "reference.png", CancellationToken.None);
        ProductionProject project = new(ProjectId.New(), "Integrity test", Now);
        project.AddAsset(new ProductionAsset(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported,
            media.StorageKey, Now, media.FileName, media.MediaType, media.Sha256), Now);
        await sourceRepository.AddAsync(project, CancellationToken.None);

        using MemoryStream validArchive = new();
        await new ProductionArchiveService(sourceRepository, sourceStorage).ExportAsync(project.Id, validArchive, CancellationToken.None);
        using MemoryStream tamperedArchive = RewriteManifestHash(validArchive, media.Sha256, new string('0', 64));

        using ProductionProjectRepository destinationRepository = new(_destinationDirectory);
        FileProductionMediaStorage destinationStorage = new(_destinationDirectory);
        ProductionArchiveException error = Assert.ThrowsAsync<ProductionArchiveException>(async () =>
        {
            await new ProductionArchiveService(destinationRepository, destinationStorage).ImportAsync(tamperedArchive, CancellationToken.None);
        });

        Assert.That(error.Code, Is.EqualTo("archive.asset_integrity_failed"));
        Assert.That(await destinationRepository.ListAsync(CancellationToken.None), Is.Empty);
        Assert.That(Directory.GetFiles(Path.Combine(_destinationDirectory, "Production", "Media")), Is.Empty);
    }

    [Test]
    public async Task ArchiveImportBackfillsLegacyAssetFormatAndDigestMetadata()
    {
        using ProductionProjectRepository sourceRepository = new(_sourceDirectory);
        FileProductionMediaStorage sourceStorage = new(_sourceDirectory);
        StoredProductionMedia stored = await sourceStorage.StoreAsync(new MemoryStream(ReferencePng), "legacy.png", CancellationToken.None);
        ProductionProject project = new(ProjectId.New(), "Legacy metadata", Now);
        project.AddAsset(new ProductionAsset(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported,
            stored.StorageKey, Now, "legacy.png"), Now);
        await sourceRepository.AddAsync(project, CancellationToken.None);

        using MemoryStream archive = new();
        await new ProductionArchiveService(sourceRepository, sourceStorage).ExportAsync(project.Id, archive, CancellationToken.None);
        using ProductionProjectRepository destinationRepository = new(_destinationDirectory);
        FileProductionMediaStorage destinationStorage = new(_destinationDirectory);
        archive.Position = 0;
        ProductionProjectRecord imported = await new ProductionArchiveService(destinationRepository, destinationStorage)
            .ImportAsync(archive, CancellationToken.None);

        ProductionAsset restored = imported.Project.Assets.Single();
        Assert.That(restored.MediaType, Is.EqualTo("image/png"));
        Assert.That(restored.Sha256, Is.EqualTo(stored.Sha256));
        Assert.That(restored.FileName, Is.EqualTo("legacy.png"));
    }

    [Test]
    public async Task ImportRejectsDuplicateProjectBeforeWritingAnyMedia()
    {
        using ProductionProjectRepository repository = new(_sourceDirectory);
        FileProductionMediaStorage storage = new(_sourceDirectory);
        StoredProductionMedia media = await storage.StoreAsync(new MemoryStream(ReferencePng), "reference.png", CancellationToken.None);
        ProductionProject project = new(ProjectId.New(), "Existing project", Now);
        project.AddAsset(new ProductionAsset(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported,
            media.StorageKey, Now, media.FileName, media.MediaType, media.Sha256), Now);
        await repository.AddAsync(project, CancellationToken.None);

        using MemoryStream archive = new();
        ProductionArchiveService service = new(repository, storage);
        await service.ExportAsync(project.Id, archive, CancellationToken.None);
        archive.Position = 0;

        ProductionApplicationException duplicate = Assert.ThrowsAsync<ProductionApplicationException>(async () =>
        {
            await service.ImportAsync(archive, CancellationToken.None);
        });
        Assert.That(duplicate.Code, Is.EqualTo("project.duplicate"));
        Assert.That((await repository.ListAsync(CancellationToken.None)), Has.Count.EqualTo(1));
        Assert.That(Directory.GetFiles(Path.Combine(_sourceDirectory, "Production", "Media")), Has.Length.EqualTo(1));
    }

    private static MemoryStream RewriteManifestHash(Stream source, string originalHash, string replacementHash)
    {
        source.Position = 0;
        using ZipArchive input = new(source, ZipArchiveMode.Read, leaveOpen: true);
        MemoryStream result = new();
        using (ZipArchive output = new(result, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in input.Entries)
            {
                ZipArchiveEntry copy = output.CreateEntry(entry.FullName, CompressionLevel.Fastest);
                using Stream destination = copy.Open();
                if (entry.FullName == "manifest.json")
                {
                    using StreamReader reader = new(entry.Open(), Encoding.UTF8);
                    string manifest = reader.ReadToEnd();
                    Assert.That(manifest, Does.Contain(originalHash));
                    byte[] bytes = Encoding.UTF8.GetBytes(manifest.Replace(originalHash, replacementHash, StringComparison.Ordinal));
                    destination.Write(bytes);
                }
                else
                {
                    using Stream media = entry.Open();
                    media.CopyTo(destination);
                }
            }
        }
        result.Position = 0;
        return result;
    }
}
