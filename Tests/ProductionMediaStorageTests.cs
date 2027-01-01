using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Studio.Production.Application;
using Studio.Production.Persistence;

namespace Studio.Tests;

[TestFixture]
public sealed class ProductionMediaStorageTests
{
    private string _dataDirectory;

    [SetUp]
    public void SetUp()
    {
        _dataDirectory = Path.Combine(Path.GetTempPath(), "pas-media-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dataDirectory))
            Directory.Delete(_dataDirectory, recursive: true);
    }

    [Test]
    public async Task FileStoreDetectsRealFormatAndRoundTripsBytesAndHash()
    {
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4];
        FileProductionMediaStorage storage = new(_dataDirectory);

        StoredProductionMedia stored = await storage.StoreAsync(new MemoryStream(png), "../../spoofed.exe", CancellationToken.None);

        Assert.That(stored.MediaType, Is.EqualTo("image/png"));
        Assert.That(stored.FileName, Is.EqualTo("spoofed.png"));
        Assert.That(stored.StorageKey, Does.Match("^media/[a-f0-9]{32}\\.png$"));
        Assert.That(stored.Sha256, Is.EqualTo(Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant()));
        Assert.That(stored.Length, Is.EqualTo(png.Length));

        await using Stream read = await storage.OpenReadAsync(stored.StorageKey, CancellationToken.None);
        using MemoryStream copy = new();
        await read.CopyToAsync(copy);
        Assert.That(copy.ToArray(), Is.EqualTo(png));
    }

    [Test]
    public async Task FileStoreRejectsUnsupportedAndEmptyFilesWithoutLeavingTemporaryFiles()
    {
        FileProductionMediaStorage storage = new(_dataDirectory);

        ProductionMediaStorageException unsupported = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
            await storage.StoreAsync(new MemoryStream([1, 2, 3, 4, 5, 6]), "fake.png", CancellationToken.None));
        Assert.That(unsupported.Code, Is.EqualTo("media.file.unsupported"));

        ProductionMediaStorageException empty = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
            await storage.StoreAsync(new MemoryStream(Array.Empty<byte>()), "empty.png", CancellationToken.None));
        Assert.That(empty.Code, Is.EqualTo("media.file.empty"));
        Assert.That(Directory.GetFiles(Path.Combine(_dataDirectory, "Production", "Media")), Is.Empty);
    }

    [Test]
    public void FileStoreRejectsForgedAndTraversalStorageKeys()
    {
        FileProductionMediaStorage storage = new(_dataDirectory);
        ProductionMediaStorageException invalid = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
            await storage.OpenReadAsync("media/../../outside.png", CancellationToken.None));
        Assert.That(invalid.Code, Is.EqualTo("media.storage_key.invalid"));
    }

    [Test]
    public async Task FileStoreDeletesCommittedMediaAndReportsMissingContent()
    {
        FileProductionMediaStorage storage = new(_dataDirectory);
        StoredProductionMedia stored = await storage.StoreAsync(
            new MemoryStream([255, 216, 255, 0, 1]), "frame.jpg", CancellationToken.None);

        await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);

        ProductionMediaStorageException missing = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
            await storage.OpenReadAsync(stored.StorageKey, CancellationToken.None));
        Assert.That(missing.Code, Is.EqualTo("media.file.missing"));
    }

    [Test]
    public async Task InMemoryStoreUsesSameSignatureRulesAndSupportsReadback()
    {
        InMemoryProductionMediaStorage storage = new();
        byte[] webp = [82, 73, 70, 70, 0, 0, 0, 0, 87, 69, 66, 80, 1, 2];
        StoredProductionMedia stored = await storage.StoreAsync(new MemoryStream(webp), "input.bin", CancellationToken.None);

        Assert.That(stored.MediaType, Is.EqualTo("image/webp"));
        Assert.That(stored.FileName, Is.EqualTo("input.webp"));
        await using Stream read = await storage.OpenReadAsync(stored.StorageKey, CancellationToken.None);
        using MemoryStream copy = new();
        await read.CopyToAsync(copy);
        Assert.That(copy.ToArray(), Is.EqualTo(webp));
    }
}
