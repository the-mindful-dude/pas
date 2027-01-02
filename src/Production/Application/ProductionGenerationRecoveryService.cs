using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>Summary of durable generation jobs reconciled during application startup.</summary>
public sealed record ProductionGenerationRecoveryResult(int RecoveredOutputs, int FailedInterruptedJobs, int AlreadyTerminalJobs);

/// <summary>
/// Reconciles generation jobs left active by an unclean process shutdown.
/// Registered output assets are authoritative evidence that a backend output reached durable storage.
/// </summary>
public sealed class ProductionGenerationRecoveryService(
    IProductionProjectRepository projects,
    ProductionGenerationService generation)
{
    private readonly IProductionProjectRepository _projects = projects ?? throw new ArgumentNullException(nameof(projects));
    private readonly ProductionGenerationService _generation = generation ?? throw new ArgumentNullException(nameof(generation));

    public async Task<ProductionGenerationRecoveryResult> RecoverInterruptedJobsAsync(CancellationToken cancellationToken)
    {
        int recovered = 0, failed = 0, terminal = 0;
        IReadOnlyList<ProductionProjectRecord> snapshot = await _projects.ListVersionedAsync(cancellationToken);
        foreach (ProductionProjectRecord projectRecord in snapshot)
        {
            foreach (ProductionGenerationJob job in projectRecord.Project.GenerationJobs
                .Where(item => item.Status is GenerationJobStatus.Queued or GenerationJobStatus.Running))
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool completed = await ReconcileJobAsync(projectRecord.Project.Id, job.Id, cancellationToken);
                if (completed) recovered++;
                else failed++;
            }
        }
        return new(recovered, failed, terminal);
    }

    private async Task<bool> ReconcileJobAsync(ProjectId projectId, GenerationJobId jobId, CancellationToken cancellationToken)
    {
        ProductionConcurrencyException lastConflict = null;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            ProductionProjectRecord current = await _projects.GetVersionedAsync(projectId, cancellationToken);
            ProductionGenerationJob job = current.Project.FindJob(jobId);
            if (job.Status is not (GenerationJobStatus.Queued or GenerationJobStatus.Running))
                return false;

            AssetId[] durableOutputs = current.Project.Assets
                .Where(asset => asset.SourceGenerationJobId == jobId)
                .Select(asset => asset.Id)
                .ToArray();
            try
            {
                if (job.Status == GenerationJobStatus.Running && durableOutputs.Length > 0)
                {
                    await _generation.CompleteAsync(projectId, jobId, durableOutputs, current.Version, cancellationToken);
                    return true;
                }

                string message = job.Status == GenerationJobStatus.Queued
                    ? "The application restarted before this generation job was dispatched."
                    : "The application restarted before this generation job reached a terminal state.";
                await _generation.FailAsync(projectId, jobId, "generation.interrupted", message, current.Version, cancellationToken);
                return false;
            }
            catch (ProductionConcurrencyException exception) when (attempt < 7)
            {
                lastConflict = exception;
            }
        }
        throw lastConflict ?? new ProductionConcurrencyException("The production changed repeatedly during generation recovery.");
    }
}

/// <summary>Runs durable generation reconciliation before the web host begins accepting requests.</summary>
public sealed class ProductionGenerationRecoveryHostedService(
    ProductionGenerationRecoveryService recovery,
    ILogger<ProductionGenerationRecoveryHostedService> logger) : IHostedService
{
    private readonly ProductionGenerationRecoveryService _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
    private readonly ILogger<ProductionGenerationRecoveryHostedService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            ProductionGenerationRecoveryResult result = await _recovery.RecoverInterruptedJobsAsync(cancellationToken);
            _logger.LogInformation(
                "Production generation recovery completed. Recovered outputs: {RecoveredOutputs}; interrupted jobs failed: {FailedInterruptedJobs}.",
                result.RecoveredOutputs, result.FailedInterruptedJobs);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // A malformed or temporarily unavailable project must be visible but must not prevent
            // the rest of the local studio from starting. A later startup retries reconciliation.
            _logger.LogError(exception, "Production generation recovery did not complete. Active jobs will be retried on the next startup.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
