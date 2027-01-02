using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>Summary of a conservative pass over durable media storage.</summary>
public sealed record ProductionMediaRecoveryResult(int Examined, int DeletedOrphans, int RetainedRecentOrphans, long DeletedBytes,
    int DeletedTemporaryFiles = 0, long DeletedTemporaryBytes = 0, int FailedTemporaryFiles = 0);

/// <summary>
/// Removes only unreferenced managed media older than the retention window. The grace period
/// protects uploads whose bytes were committed immediately before a process interruption.
/// </summary>
public sealed class ProductionMediaRecoveryService(
    ProductionProjectService projects,
    IProductionMediaInventory inventory,
    IProductionMediaStorage storage,
    TimeProvider timeProvider)
{
    public static readonly TimeSpan DefaultOrphanRetention = TimeSpan.FromDays(7);
    private readonly ProductionProjectService _projects = projects ?? throw new ArgumentNullException(nameof(projects));
    private readonly IProductionMediaInventory _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
    private readonly IProductionMediaStorage _storage = storage ?? throw new ArgumentNullException(nameof(storage));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<ProductionMediaRecoveryResult> ReconcileOrphansAsync(
        CancellationToken cancellationToken,
        TimeSpan? retention = null)
    {
        TimeSpan grace = retention ?? DefaultOrphanRetention;
        if (grace <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(retention), "Media orphan retention must be positive.");

        IReadOnlyList<ProductionProjectRecord> records =
            await _projects.ListVersionedAsync(cancellationToken);
        HashSet<string> referenced = new(StringComparer.Ordinal);
        foreach (var record in records)
        {
            foreach (var asset in record.Project.Assets)
                referenced.Add(asset.StorageKey);
        }

        DateTimeOffset cutoff = _timeProvider.GetUtcNow() - grace;
        IReadOnlyList<StoredProductionMediaInfo> files = await _inventory.ListAsync(cancellationToken);
        int deleted = 0, recent = 0;
        long deletedBytes = 0;
        foreach (StoredProductionMediaInfo file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (referenced.Contains(file.StorageKey))
                continue;
            if (file.LastModifiedUtc > cutoff)
            {
                recent++;
                continue;
            }

            await _storage.DeleteAsync(file.StorageKey, cancellationToken);
            deleted++;
            deletedBytes = checked(deletedBytes + file.Length);
        }

        TemporaryMediaCleanupResult temporary = await _inventory.CleanupTemporaryFilesAsync(cutoff, cancellationToken);
        return new(files.Count, deleted, recent, deletedBytes,
            temporary.DeletedFiles, temporary.DeletedBytes, temporary.FailedFiles);
    }
}

/// <summary>Performs orphan cleanup during durable host startup, before normal request handling.</summary>
public sealed class ProductionMediaRecoveryHostedService(
    ProductionMediaRecoveryService recovery,
    ILogger<ProductionMediaRecoveryHostedService> logger) : IHostedService
{
    private readonly ProductionMediaRecoveryService _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
    private readonly ILogger<ProductionMediaRecoveryHostedService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            ProductionMediaRecoveryResult result = await _recovery.ReconcileOrphansAsync(cancellationToken);
            _logger.LogInformation(
                "Production media reconciliation completed. Examined: {Examined}; deleted aged orphans: {DeletedOrphans}; retained recent orphans: {RetainedRecentOrphans}; reclaimed bytes: {DeletedBytes}; deleted stale upload temp files: {DeletedTemporaryFiles} ({DeletedTemporaryBytes} bytes); temp cleanup failures: {FailedTemporaryFiles}.",
                result.Examined, result.DeletedOrphans, result.RetainedRecentOrphans, result.DeletedBytes,
                result.DeletedTemporaryFiles, result.DeletedTemporaryBytes, result.FailedTemporaryFiles);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Cleanup is maintenance, not a startup prerequisite. A later startup retries it.
            _logger.LogError(exception, "Production media reconciliation did not complete; orphan cleanup will be retried on a later startup.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
