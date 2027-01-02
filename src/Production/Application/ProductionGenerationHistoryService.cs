using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>Validated query options for project-owned generation history.</summary>
public sealed record ProductionGenerationHistoryQuery(
    SceneId? SceneId,
    ShotId? ShotId,
    GenerationJobStatus? Status,
    string Search,
    int Offset,
    int Limit);

/// <summary>A stable, versioned page of jobs from exactly one project aggregate.</summary>
public sealed record ProductionGenerationHistoryPage(
    long ProjectVersion,
    int Total,
    int Offset,
    int Limit,
    IReadOnlyList<ProductionGenerationJob> Jobs);

/// <summary>Queries generation history without coupling filtering or pagination to the HTTP layer.</summary>
public sealed class ProductionGenerationHistoryService(IProductionProjectRepository projects)
{
    private readonly IProductionProjectRepository _projects = projects ?? throw new ArgumentNullException(nameof(projects));

    public async Task<ProductionGenerationHistoryPage> ListAsync(
        ProjectId projectId,
        ProductionGenerationHistoryQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (projectId.IsEmpty)
            throw new ProductionDomainException("project.id.invalid", "A valid project ID is required.");
        if (query.Offset is < 0 or > 1_000_000 || query.Limit is < 1 or > 100)
            throw new ProductionDomainException("generation.page.invalid", "Generation history pagination is outside the supported range.");
        if ((query.SceneId.HasValue && query.SceneId.Value.IsEmpty)
            || (query.ShotId.HasValue && query.ShotId.Value.IsEmpty))
            throw new ProductionDomainException("generation.filter_id.invalid", "Generation history filters must use non-empty scene and shot IDs.");
        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
            throw new ProductionDomainException("generation.status.invalid", "The requested generation status is not supported.");
        string search = query.Search?.Trim() ?? "";
        if (search.Length > 200)
            throw new ProductionDomainException("generation.search.too_long", "Generation history search is limited to 200 characters.");

        ProductionProjectRecord record = await _projects.GetVersionedAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");

        IEnumerable<ProductionGenerationJob> filtered = record.Project.GenerationJobs;
        if (query.SceneId.HasValue) filtered = filtered.Where(job => job.SceneId == query.SceneId);
        if (query.ShotId.HasValue) filtered = filtered.Where(job => job.ShotId == query.ShotId);
        if (query.Status.HasValue) filtered = filtered.Where(job => job.Status == query.Status.Value);
        if (search.Length > 0)
        {
            filtered = filtered.Where(job =>
                job.EngineKey.Contains(search, StringComparison.OrdinalIgnoreCase)
                || job.Prompt.Contains(search, StringComparison.OrdinalIgnoreCase)
                || job.NegativePrompt.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (job.DispatchReference?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (job.ErrorCode?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (job.ErrorMessage?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        ProductionGenerationJob[] ordered = filtered
            .OrderByDescending(job => job.CreatedUtc)
            .ThenByDescending(job => job.Id.ToString(), StringComparer.Ordinal)
            .ToArray();
        ProductionGenerationJob[] page = ordered.Skip(query.Offset).Take(query.Limit).ToArray();
        return new ProductionGenerationHistoryPage(record.Version, ordered.Length, query.Offset, query.Limit, page);
    }
}
