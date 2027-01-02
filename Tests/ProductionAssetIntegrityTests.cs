using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Studio.Production.Application;
using Studio.Production.Domain;
using Studio.Production.Persistence;

namespace Studio.Tests;

[TestFixture]
public sealed class ProductionAssetIntegrityTests
{
    private string _dataDirectory;

    [SetUp]
    public void SetUp()
    {
        _dataDirectory = Path.Combine(Path.GetTempPath(), "pas-asset-integrity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dataDirectory))
            Directory.Delete(_dataDirectory, recursive: true);
    }

    [Test]
    public async Task InspectionDetectsMediaTypeMetadataMismatch()
    {
        using ProductionProjectRepository repository = new(_dataDirectory);
        FileProductionMediaStorage storage = new(_dataDirectory);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        ProductionProject project = new(ProjectId.New(), "Metadata mismatch", now);
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3];
        StoredProductionMedia stored = await storage.StoreAsync(new MemoryStream(png), "frame.png", CancellationToken.None);
        ProductionAsset asset = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported,
            stored.StorageKey, now, stored.FileName, "image/jpeg", stored.Sha256);
        project.AddAsset(asset, now);
        await repository.AddAsync(project, CancellationToken.None);

        ProductionAssetIntegrityService integrity = new(repository, storage, TimeProvider.System);
        ProductionAssetIntegrityReport report = await integrity.InspectProjectAsync(project.Id, CancellationToken.None);

        Assert.That(report.MetadataMismatch, Is.EqualTo(1));
        Assert.That(report.Assets.Single().ActualMediaType, Is.EqualTo("image/png"));
        Assert.That(report.Assets.Single().Status, Is.EqualTo("MetadataMismatch"));
    }

    [Test]
    public async Task InspectionDetectsHealthyTamperedInvalidAndMissingMediaWithoutMutatingProject()
    {
        using ProductionProjectRepository repository = new(_dataDirectory);
        FileProductionMediaStorage storage = new(_dataDirectory);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        ProductionProject project = new(ProjectId.New(), "Integrity", now);
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4];
        StoredProductionMedia stored = await storage.StoreAsync(new MemoryStream(png), "frame.png", CancellationToken.None);
        ProductionAsset asset = new(AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported,
            stored.StorageKey, now, stored.FileName, stored.MediaType, stored.Sha256);
        project.AddAsset(asset, now);
        await repository.AddAsync(project, CancellationToken.None);
        ProductionAssetIntegrityService integrity = new(repository, storage, TimeProvider.System);

        ProductionAssetIntegrityReport healthy = await integrity.InspectProjectAsync(project.Id, CancellationToken.None);
        Assert.That(healthy.Healthy, Is.EqualTo(1));
        Assert.That(healthy.Assets.Single().Status, Is.EqualTo("Healthy"));

        string path = Path.Combine(_dataDirectory, "Production", "Media", stored.StorageKey.Substring(6));
        byte[] tampered = [137, 80, 78, 71, 13, 10, 26, 10, 9, 2, 3, 4];
        await File.WriteAllBytesAsync(path, tampered);
        ProductionAssetIntegrityReport mismatch = await integrity.InspectProjectAsync(project.Id, CancellationToken.None);
        Assert.That(mismatch.HashMismatch, Is.EqualTo(1));
        Assert.That(mismatch.Assets.Single().ActualSha256, Is.Not.EqualTo(stored.Sha256));

        await File.WriteAllBytesAsync(path, new byte[] { 1, 2, 3, 4, 5, 6 });
        ProductionAssetIntegrityReport invalid = await integrity.InspectProjectAsync(project.Id, CancellationToken.None);
        Assert.That(invalid.InvalidFormat, Is.EqualTo(1));

        File.Delete(path);
        ProductionAssetIntegrityReport missing = await integrity.InspectProjectAsync(project.Id, CancellationToken.None);
        Assert.That(missing.Missing, Is.EqualTo(1));
        ProductionProject persisted = await repository.GetAsync(project.Id, CancellationToken.None);
        Assert.That(persisted.Assets.Single().Id, Is.EqualTo(asset.Id));
        Assert.That((await repository.GetVersionedAsync(project.Id, CancellationToken.None)).Version, Is.EqualTo(1));
    }
}
