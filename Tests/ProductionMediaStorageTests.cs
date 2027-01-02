using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Studio.Production.Application;
using Studio.Production.Persistence;
using Studio.Production.Domain;

namespace Studio.Tests;

[TestFixture]
public sealed class ProductionMediaStorageTests
{
    private sealed class ConflictingProjectRepository(IProductionProjectRepository inner) : IProductionProjectRepository
    {
        public Task<ProductionProject> GetAsync(ProjectId projectId, CancellationToken cancellationToken)
            => inner.GetAsync(projectId, cancellationToken);
        public Task<System.Collections.Generic.IReadOnlyList<ProductionProject>> ListAsync(CancellationToken cancellationToken)
            => inner.ListAsync(cancellationToken);
        public Task<ProductionProjectRecord> GetVersionedAsync(ProjectId projectId, CancellationToken cancellationToken)
            => inner.GetVersionedAsync(projectId, cancellationToken);
        public Task<System.Collections.Generic.IReadOnlyList<ProductionProjectRecord>> ListVersionedAsync(CancellationToken cancellationToken)
            => inner.ListVersionedAsync(cancellationToken);
        public Task AddAsync(ProductionProject project, CancellationToken cancellationToken)
            => inner.AddAsync(project, cancellationToken);
        public Task SaveAsync(ProductionProject project, long expectedVersion, CancellationToken cancellationToken)
            => inner.SaveAsync(project, expectedVersion + 1, cancellationToken);
    }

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

    private sealed class IOExceptionWithNativeCode(int nativeCode) : IOException("Simulated storage error.")
    {
        public IOExceptionWithNativeCode() : this(0) { }
        public void SetNativeCode(int value) => HResult = unchecked((int)(0x80070000 | value));
    }

    private sealed class FailingReadStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            IOExceptionWithNativeCode failure = new();
            failure.SetNativeCode(28);
            throw failure;
        }
    }

    [TestCase(28)]
    [TestCase(39)]
    [TestCase(112)]
    public void StorageWriteFailureMapsKnownDiskFullCodesToInsufficientStorage(int nativeCode)
    {
        var classifier = typeof(FileProductionMediaStorage).GetMethod(
            "CreateStorageWriteException", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.That(classifier, Is.Not.Null);
        IOExceptionWithNativeCode failure = new();
        failure.SetNativeCode(nativeCode);

        ProductionMediaStorageException mapped = (ProductionMediaStorageException)classifier.Invoke(null, [failure]);

        Assert.That(mapped.Code, Is.EqualTo("media.storage.disk_full"));
        Assert.That(mapped.InnerException, Is.SameAs(failure));
        Assert.That(mapped.Message, Does.Contain("Free disk space"));
    }

    [Test]
    public void NonDiskFullStorageFailureUsesGenericWriteError()
    {
        var classifier = typeof(FileProductionMediaStorage).GetMethod(
            "CreateStorageWriteException", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        IOExceptionWithNativeCode failure = new();
        failure.SetNativeCode(5);

        ProductionMediaStorageException mapped = (ProductionMediaStorageException)classifier.Invoke(null, [failure]);

        Assert.That(mapped.Code, Is.EqualTo("media.storage.write_failed"));
    }

    [Test]
    public async Task SourceReadFailureIsNotMisreportedAsStorageDiskFull()
    {
        FileProductionMediaStorage storage = new(_dataDirectory);
        ProductionMediaStorageException failure = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
            await storage.StoreAsync(new FailingReadStream(), "broken.png", CancellationToken.None));

        Assert.That(failure.Code, Is.EqualTo("media.stream.read_failed"));
        Assert.That(Directory.GetFiles(Path.Combine(_dataDirectory, "Production", "Media")), Is.Empty);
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
        {
            await storage.StoreAsync(new MemoryStream([1, 2, 3, 4, 5, 6]), "fake.png", CancellationToken.None);
        });
        Assert.That(unsupported.Code, Is.EqualTo("media.file.unsupported"));

        ProductionMediaStorageException empty = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
        {
            await storage.StoreAsync(new MemoryStream(Array.Empty<byte>()), "empty.png", CancellationToken.None);
        });
        Assert.That(empty.Code, Is.EqualTo("media.file.empty"));
        Assert.That(Directory.GetFiles(Path.Combine(_dataDirectory, "Production", "Media")), Is.Empty);
    }

    [Test]
    public async Task FileStoreEnforcesConfiguredSizeLimitAndCleansPartialUpload()
    {
        FileProductionMediaStorage storage = new(_dataDirectory, maximumFileLength: 8);
        ProductionMediaStorageException tooLarge = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
        {
            await storage.StoreAsync(new MemoryStream([137, 80, 78, 71, 13, 10, 26, 10, 1]),
                "large.png", CancellationToken.None);
        });

        Assert.That(tooLarge.Code, Is.EqualTo("media.file.too_large"));
        Assert.That(Directory.GetFiles(Path.Combine(_dataDirectory, "Production", "Media")), Is.Empty);
    }

    [Test]
    public void FileStoreRejectsForgedAndTraversalStorageKeys()
    {
        FileProductionMediaStorage storage = new(_dataDirectory);
        ProductionMediaStorageException invalid = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
        {
            await storage.OpenReadAsync("media/../../outside.png", CancellationToken.None);
        });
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
        {
            await storage.OpenReadAsync(stored.StorageKey, CancellationToken.None);
        });
        Assert.That(missing.Code, Is.EqualTo("media.file.missing"));
    }

    [Test]
    public async Task StableOutputIdentityReusesMatchingBytesAndRejectsChangedBytes()
    {
        FileProductionMediaStorage storage = new(_dataDirectory);
        Guid stableId = Guid.NewGuid();
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2];
        StoredProductionMedia first = await storage.StoreAsync(new MemoryStream(png), "frame.png", CancellationToken.None, stableId);
        FileProductionMediaStorage restartedStorage = new(_dataDirectory);
        StoredProductionMedia retry = await restartedStorage.StoreAsync(new MemoryStream(png), "frame.png", CancellationToken.None, stableId);

        Assert.That(retry.StorageKey, Is.EqualTo(first.StorageKey));
        Assert.That(retry.AlreadyExisted, Is.True);
        ProductionMediaStorageException conflict = Assert.ThrowsAsync<ProductionMediaStorageException>(async () =>
        {
            await restartedStorage.StoreAsync(new MemoryStream([137, 80, 78, 71, 13, 10, 26, 10, 9, 9]),
                "frame.png", CancellationToken.None, stableId);
        });
        Assert.That(conflict.Code, Is.EqualTo("media.storage.idempotency_conflict"));
        Assert.That(Directory.GetFiles(Path.Combine(_dataDirectory, "Production", "Media")), Has.Length.EqualTo(1));
    }

    [Test]
    public async Task FailedAggregateCommitCompensatesByDeletingTheNewlyStoredMedia()
    {
        using ProductionProjectRepository repository = new(_dataDirectory);
        ProductionProject project = new(ProjectId.New(), "Rollback", DateTimeOffset.UtcNow);
        ProductionScene scene = project.AddScene("Scene", DateTimeOffset.UtcNow);
        ProductionShot shot = project.AddShot(scene.Id, "Shot", DateTimeOffset.UtcNow);
        await repository.AddAsync(project, CancellationToken.None);
        FileProductionMediaStorage storage = new(_dataDirectory);
        ProductionAssetService assets = new(new ConflictingProjectRepository(repository), storage, TimeProvider.System);

        ProductionConcurrencyException conflict = Assert.ThrowsAsync<ProductionConcurrencyException>(async () =>
        {
            await assets.ImportAsync(project.Id, new MemoryStream([137, 80, 78, 71, 13, 10, 26, 10]),
                "reference.png", scene.Id, shot.Id, ShotAssetUsage.Reference, 1, CancellationToken.None);
        });

        Assert.That(conflict, Is.Not.Null);
        string mediaDirectory = Path.Combine(_dataDirectory, "Production", "Media");
        Assert.That(Directory.GetFiles(mediaDirectory), Is.Empty);
        ProductionProject restored = await repository.GetAsync(project.Id, CancellationToken.None);
        Assert.That(restored.Assets, Is.Empty);
    }

    [Test]
    public async Task StartupMediaRecoveryDeletesOnlyAgedUnreferencedFiles()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using ProductionProjectRepository repository = new(_dataDirectory);
        ProductionProject project = new(ProjectId.New(), "Referenced media", now);
        Guid referencedId = Guid.NewGuid();
        ProductionAsset referencedAsset = new(
            AssetId.New(), project.Id, AssetMediaKind.Image, AssetOrigin.Imported,
            "media/" + referencedId.ToString("N") + ".png", now, "kept.png", "image/png", new string('a', 64));
        project.AddAsset(referencedAsset, now);
        await repository.AddAsync(project, CancellationToken.None);

        FileProductionMediaStorage storage = new(_dataDirectory);
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3];
        StoredProductionMedia referenced = await storage.StoreAsync(new MemoryStream(png), "kept.png", CancellationToken.None, referencedId);
        StoredProductionMedia orphan = await storage.StoreAsync(new MemoryStream(png), "orphan.png", CancellationToken.None);
        StoredProductionMedia recent = await storage.StoreAsync(new MemoryStream(png), "recent.png", CancellationToken.None);

        string mediaRoot = Path.Combine(_dataDirectory, "Production", "Media");
        File.SetLastWriteTimeUtc(Path.Combine(mediaRoot, referenced.StorageKey.Substring(6)), now.AddDays(-9).UtcDateTime);
        File.SetLastWriteTimeUtc(Path.Combine(mediaRoot, orphan.StorageKey.Substring(6)), now.AddDays(-9).UtcDateTime);
        File.SetLastWriteTimeUtc(Path.Combine(mediaRoot, recent.StorageKey.Substring(6)), now.AddDays(-2).UtcDateTime);
        string interruptedTemporary = Path.Combine(mediaRoot, "." + Guid.NewGuid().ToString("N") + ".tmp");
        string recentTemporary = Path.Combine(mediaRoot, "." + Guid.NewGuid().ToString("N") + ".tmp");
        string unrecognizedTemporary = Path.Combine(mediaRoot, ".not-a-guid.tmp");
        string unrelatedFile = Path.Combine(mediaRoot, Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllTextAsync(interruptedTemporary, "partial");
        File.SetLastWriteTimeUtc(interruptedTemporary, now.AddDays(-9).UtcDateTime);
        await File.WriteAllTextAsync(recentTemporary, "active upload");
        await File.WriteAllTextAsync(unrecognizedTemporary, "unrecognized");
        await File.WriteAllTextAsync(unrelatedFile, "not managed media");

        TimeProvider clock = new FixedMediaTimeProvider(now);
        ProductionProjectService projects = new(repository, clock);
        ProductionMediaRecoveryService recovery = new(projects, storage, storage, clock);
        ProductionMediaRecoveryResult result = await recovery.ReconcileOrphansAsync(
            CancellationToken.None, TimeSpan.FromDays(7));

        Assert.That(result.Examined, Is.EqualTo(3));
        Assert.That(result.DeletedOrphans, Is.EqualTo(1));
        Assert.That(result.RetainedRecentOrphans, Is.EqualTo(1));
        Assert.That(result.DeletedBytes, Is.EqualTo(png.Length));
        Assert.That(result.DeletedTemporaryFiles, Is.EqualTo(1));
        Assert.That(result.DeletedTemporaryBytes, Is.EqualTo("partial".Length));
        Assert.That(result.FailedTemporaryFiles, Is.Zero);
        Assert.That(File.Exists(Path.Combine(mediaRoot, referenced.StorageKey.Substring(6))), Is.True);
        Assert.That(File.Exists(Path.Combine(mediaRoot, orphan.StorageKey.Substring(6))), Is.False);
        Assert.That(File.Exists(Path.Combine(mediaRoot, recent.StorageKey.Substring(6))), Is.True);
        Assert.That(File.Exists(interruptedTemporary), Is.False);
        Assert.That(File.Exists(recentTemporary), Is.True);
        Assert.That(File.Exists(unrecognizedTemporary), Is.True);
        Assert.That(File.Exists(unrelatedFile), Is.True);
    }

    private sealed class FixedMediaTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Test]
    public async Task TemporaryCleanupRetainsRecentAndActivelyLockedUploads()
    {
        FileProductionMediaStorage storage = new(_dataDirectory);
        string mediaRoot = Path.Combine(_dataDirectory, "Production", "Media");
        string stale = Path.Combine(mediaRoot, "." + Guid.NewGuid().ToString("N") + ".tmp");
        string locked = Path.Combine(mediaRoot, "." + Guid.NewGuid().ToString("N") + ".tmp");
        string recent = Path.Combine(mediaRoot, "." + Guid.NewGuid().ToString("N") + ".tmp");
        await File.WriteAllTextAsync(stale, "stale");
        await File.WriteAllTextAsync(locked, "locked");
        await File.WriteAllTextAsync(recent, "recent");
        DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddDays(-7);
        File.SetLastWriteTimeUtc(stale, cutoff.AddDays(-1).UtcDateTime);
        File.SetLastWriteTimeUtc(locked, cutoff.AddDays(-1).UtcDateTime);

        await using FileStream activeUpload = new(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        TemporaryMediaCleanupResult result = await storage.CleanupTemporaryFilesAsync(cutoff, CancellationToken.None);

        Assert.That(result.DeletedFiles, Is.EqualTo(1));
        Assert.That(result.DeletedBytes, Is.EqualTo("stale".Length));
        Assert.That(result.FailedFiles, Is.EqualTo(1));
        Assert.That(File.Exists(stale), Is.False);
        Assert.That(File.Exists(locked), Is.True);
        Assert.That(File.Exists(recent), Is.True);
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
