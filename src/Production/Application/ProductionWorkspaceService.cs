using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>Application use cases for scene, shot and project asset-library organization.</summary>
public sealed class ProductionWorkspaceService(IProductionProjectRepository projects, TimeProvider timeProvider)
{
    private readonly IProductionProjectRepository _projects = projects ?? throw new ArgumentNullException(nameof(projects));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<ProductionShot> AddShotAsync(ProjectId projectId, SceneId sceneId, string name, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        ProductionShot shot = project.AddShot(sceneId, name, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
        return shot;
    }

    public async Task RenameSceneAsync(ProjectId projectId, SceneId sceneId, string name, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.RenameScene(sceneId, name, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task RenameShotAsync(ProjectId projectId, SceneId sceneId, ShotId shotId, string name, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.RenameShot(sceneId, shotId, name, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task UpdateShotPromptsAsync(ProjectId projectId, SceneId sceneId, ShotId shotId, string prompt, string negativePrompt, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.UpdateShotPrompts(sceneId, shotId, prompt, negativePrompt, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task SetShotDurationAsync(ProjectId projectId, SceneId sceneId, ShotId shotId, int? durationMilliseconds, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.SetShotDuration(sceneId, shotId, durationMilliseconds, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task MoveShotAsync(ProjectId projectId, SceneId sceneId, ShotId shotId, int newOrder, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.MoveShot(sceneId, shotId, newOrder, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task AddAssetAsync(ProjectId projectId, ProductionAsset asset, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.AddAsset(asset, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task AttachAssetAsync(ProjectId projectId, SceneId sceneId, ShotId shotId, AssetId assetId, ShotAssetUsage usage, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.AttachAssetToShot(sceneId, shotId, assetId, usage, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    private async Task<ProductionProject> GetProjectAsync(ProjectId projectId, CancellationToken cancellationToken)
        => await _projects.GetAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
}
