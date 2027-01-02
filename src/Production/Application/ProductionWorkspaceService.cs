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


    public async Task<ProductionScene> AddSceneAsync(ProjectId projectId, string name, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        ProductionScene scene = project.AddScene(name, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
        return scene;
    }

    public async Task UpdateSceneAsync(ProjectId projectId, SceneId sceneId, string? name, string? description, long expectedVersion, CancellationToken cancellationToken)
    {
        if (name is null && description is null)
            throw new ProductionDomainException("scene.update.empty", "Supply a scene name or description.");
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (name is not null) project.RenameScene(sceneId, name, now);
        if (description is not null) project.UpdateSceneDescription(sceneId, description, now);
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task MoveSceneAsync(ProjectId projectId, SceneId sceneId, int order, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.MoveScene(sceneId, order, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task ArchiveSceneAsync(ProjectId projectId, SceneId sceneId, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.ArchiveScene(sceneId, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task UpdateShotAsync(ProjectId projectId, SceneId sceneId, ShotId shotId, string? name, string? brief,
        string? prompt, string? negativePrompt, int? durationMilliseconds, bool clearDuration, long expectedVersion, CancellationToken cancellationToken)
    {
        if (name is null && brief is null && prompt is null && negativePrompt is null && durationMilliseconds is null && !clearDuration)
            throw new ProductionDomainException("shot.update.empty", "Supply at least one shot field to update.");
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (name is not null) project.RenameShot(sceneId, shotId, name, now);
        if (brief is not null) project.UpdateShotBrief(sceneId, shotId, brief, now);
        if (prompt is not null || negativePrompt is not null)
        {
            ProductionShot shot = project.FindShot(sceneId, shotId);
            project.UpdateShotPrompts(sceneId, shotId, prompt ?? shot.Prompt, negativePrompt ?? shot.NegativePrompt, now);
        }
        if (durationMilliseconds.HasValue || clearDuration) project.SetShotDuration(sceneId, shotId, durationMilliseconds, now);
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task MoveShotAsync(ProjectId projectId, SceneId sceneId, ShotId shotId, int order, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.MoveShot(sceneId, shotId, order, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

    public async Task ArchiveShotAsync(ProjectId projectId, SceneId sceneId, ShotId shotId, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProject project = await GetProjectAsync(projectId, cancellationToken);
        project.ArchiveShot(sceneId, shotId, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(project, expectedVersion, cancellationToken);
    }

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

    public async Task DetachAssetAsync(ProjectId projectId, SceneId sceneId, ShotId shotId, AssetId assetId,
        ShotAssetUsage usage, long expectedVersion, CancellationToken cancellationToken)
    {
        ProductionProjectRecord record = await _projects.GetVersionedAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
        if (record.Version != expectedVersion)
            throw new ProductionConcurrencyException("The project changed before the shot asset reference could be detached.");
        record.Project.DetachAssetFromShot(sceneId, shotId, assetId, usage, _timeProvider.GetUtcNow());
        await _projects.SaveAsync(record.Project, expectedVersion, cancellationToken);
    }

    private async Task<ProductionProject> GetProjectAsync(ProjectId projectId, CancellationToken cancellationToken)
        => await _projects.GetAsync(projectId, cancellationToken)
            ?? throw new ProductionApplicationException("project.not_found", "The requested production project does not exist.");
}
