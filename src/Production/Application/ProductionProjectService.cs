using System;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>Application use cases for project creation and organization.</summary>
public sealed class ProductionProjectService(IProductionProjectRepository projects, TimeProvider timeProvider)
{
    private readonly IProductionProjectRepository _projects = projects ?? throw new ArgumentNullException(nameof(projects));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<ProductionProject> CreateAsync(string name, string description, CancellationToken cancellationToken)
    {
        ProductionProject project = new(ProjectId.New(), name, _timeProvider.GetUtcNow(), description);
        await _projects.AddAsync(project, cancellationToken);
        return project;
    }

    public async Task<System.Collections.Generic.IReadOnlyList<ProductionProject>> ListAsync(CancellationToken cancellationToken)
        => await _projects.ListAsync(cancellationToken);

    public async Task<System.Collections.Generic.IReadOnlyList<ProductionProjectRecord>> ListVersionedAsync(CancellationToken cancellationToken)
        => await _projects.ListVersionedAsync(cancellationToken);

    public async Task<ProductionProjectRecord> GetVersionedAsync(ProjectId projectId, CancellationToken cancellationToken)
        => await _projects.GetVersionedAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");

    public async Task<ProductionProject> GetAsync(ProjectId projectId, CancellationToken cancellationToken)
        => await _projects.GetAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");

    public async Task<ProductionScene> AddSceneAsync(
        ProjectId projectId,
        string name,
        long expectedVersion,
        CancellationToken cancellationToken)
    {
        ProductionProject project = await GetAsync(projectId, cancellationToken);
        ProductionScene scene = project.AddScene(name, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
        return scene;
    }

    public async Task UpdateDescriptionAsync(ProjectId projectId, string description, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetAsync(projectId, cancellationToken);
        project.UpdateDescription(description, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task RenameAsync(ProjectId projectId, string name, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetAsync(projectId, cancellationToken);
        project.Rename(name, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task MoveSceneAsync(ProjectId projectId, SceneId sceneId, int newOrder, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetAsync(projectId, cancellationToken);
        project.MoveScene(sceneId, newOrder, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    /// <summary>Updates project name and description as one optimistic-concurrency transaction.</summary>
    public async Task UpdateMetadataAsync(ProjectId projectId, string? name, string? description, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetAsync(projectId, cancellationToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (name is not null) project.Rename(name, now);
        if (description is not null) project.UpdateDescription(description, now);
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task ActivateAsync(ProjectId projectId, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetAsync(projectId, cancellationToken);
        project.Activate(_timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }


    public async Task RestoreAsync(ProjectId projectId, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetAsync(projectId, cancellationToken);
        project.Restore(_timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task ArchiveAsync(ProjectId projectId, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetAsync(projectId, cancellationToken);
        project.Archive(_timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }
}
