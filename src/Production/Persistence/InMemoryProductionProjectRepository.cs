using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Application;
using Studio.Production.Domain;

namespace Studio.Production.Persistence;

/// <summary>Process-local repository used when the host explicitly disables persistence.</summary>
/// <remarks>Aggregates are copied on every boundary so unsaved mutations cannot leak into stored state.</remarks>
public sealed class InMemoryProductionProjectRepository : IProductionProjectRepository
{
    private readonly object _gate = new();
    private readonly Dictionary<ProjectId, (ProductionProject Project, long Version)> _projects = [];

    public Task<ProductionProject> GetAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
            return Task.FromResult(_projects.TryGetValue(projectId, out var item) ? Copy(item.Project, item.Version) : null);
    }

    public Task<IReadOnlyList<ProductionProject>> ListAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
            return Task.FromResult<IReadOnlyList<ProductionProject>>(_projects.Values
                .OrderByDescending(item => item.Project.UpdatedUtc)
                .Select(item => Copy(item.Project, item.Version)).ToList().AsReadOnly());
    }

    public Task<ProductionProjectRecord> GetVersionedAsync(ProjectId projectId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
            return Task.FromResult(_projects.TryGetValue(projectId, out var item)
                ? new ProductionProjectRecord(Copy(item.Project, item.Version), item.Version) : null);
    }

    public Task<IReadOnlyList<ProductionProjectRecord>> ListVersionedAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
            return Task.FromResult<IReadOnlyList<ProductionProjectRecord>>(_projects.Values
                .OrderByDescending(item => item.Project.UpdatedUtc)
                .Select(item => new ProductionProjectRecord(Copy(item.Project, item.Version), item.Version))
                .ToList().AsReadOnly());
    }

    public Task AddAsync(ProductionProject project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_projects.ContainsKey(project.Id))
                throw new ProductionApplicationException("project.duplicate", "A project with this ID already exists.");
            _projects.Add(project.Id, (Copy(project, 1), 1));
        }
        return Task.CompletedTask;
    }

    public Task SaveAsync(ProductionProject project, long expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_projects.TryGetValue(project.Id, out var current))
                throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
            if (current.Version != expectedVersion)
                throw new ProductionConcurrencyException("The project changed after it was read. Reload before saving.");
            long nextVersion = checked(expectedVersion + 1);
            _projects[project.Id] = (Copy(project, nextVersion), nextVersion);
        }
        return Task.CompletedTask;
    }

    private static ProductionProject Copy(ProductionProject project, long version)
        => ProductionProjectDocumentMapper.ToDomain(ProductionProjectDocumentMapper.FromDomain(project, version));
}
