using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Studio.Production.Application;
using Studio.Production.Domain;

namespace Studio.Production.Web;

/// <summary>HTTP boundary for project workspace lifecycle and metadata operations.</summary>
public static class ProductionWorkspaceEndpoints
{
    public static IEndpointRouteBuilder MapProductionWorkspaceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/production/projects");
        group.MapGet("/", ListAsync);
        group.MapPost("/", CreateAsync);
        group.MapGet("/{projectId}", GetAsync);
        group.MapPut("/{projectId}", UpdateAsync);
        group.MapPost("/{projectId}/archive", ArchiveAsync);
        group.MapPost("/{projectId}/restore", RestoreAsync);
        group.MapPost("/{projectId}/scenes", CreateSceneAsync);
        group.MapPut("/{projectId}/scenes/{sceneId}", UpdateSceneAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/move", MoveSceneAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/archive", ArchiveSceneAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/shots", CreateShotAsync);
        group.MapPut("/{projectId}/scenes/{sceneId}/shots/{shotId}", UpdateShotAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/shots/{shotId}/move", MoveShotAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/shots/{shotId}/archive", ArchiveShotAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(ProductionProjectService service, CancellationToken cancellationToken)
    {
        var projects = await service.ListVersionedAsync(cancellationToken);
        return Results.Ok(projects.Select(ToSummary));
    }

    private static async Task<IResult> CreateAsync(CreateProjectRequest request, ProductionProjectService service, CancellationToken cancellationToken)
    {
        try
        {
            ProductionProject project = await service.CreateAsync(request.Name, request.Description ?? "", cancellationToken);
            ProductionProjectRecord record = await service.GetVersionedAsync(project.Id, cancellationToken);
            return Results.Created($"/api/production/projects/{project.Id}", ToSummary(record));
        }
        catch (ProductionDomainException exception)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = [exception.Message] },
                extensions: new Dictionary<string, object?> { ["code"] = exception.Code });
        }
    }

    private static async Task<IResult> GetAsync(string projectId, ProductionProjectService service, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        try
        {
            return Results.Ok(ToDetails(await service.GetVersionedAsync(id, cancellationToken)));
        }
        catch (ProductionApplicationException exception) when (exception.Code == "project.not_found")
        {
            return Results.NotFound(new { code = exception.Code, message = exception.Message });
        }
    }

    private static async Task<IResult> UpdateAsync(string projectId, UpdateProjectRequest request, HttpRequest httpRequest, ProductionProjectService service, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        if (!TryGetVersion(httpRequest, request.Version, out long version))
            return Results.BadRequest(new { code = "project.version.required", message = "Supply the current version in the version field or If-Match header." });
        if (request.Name is null && request.Description is null)
            return Results.BadRequest(new { code = "project.update.empty" });
        try
        {
            await service.UpdateMetadataAsync(id, request.Name, request.Description, version, cancellationToken);
            return Results.Ok(ToDetails(await service.GetVersionedAsync(id, cancellationToken)));
        }
        catch (ProductionConcurrencyException exception)
        {
            return Results.Conflict(new { code = "project.concurrency_conflict", message = exception.Message });
        }
        catch (ProductionApplicationException exception) when (exception.Code == "project.not_found")
        {
            return Results.NotFound(new { code = exception.Code, message = exception.Message });
        }
        catch (ProductionDomainException exception)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["project"] = [exception.Message] },
                extensions: new Dictionary<string, object?> { ["code"] = exception.Code });
        }
    }


    private static async Task<IResult> RestoreAsync(string projectId, HttpRequest httpRequest, ProductionProjectService service, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        if (!TryGetVersion(httpRequest, null, out long version))
            return Results.BadRequest(new { code = "project.version.required" });
        try
        {
            await service.RestoreAsync(id, version, cancellationToken);
            return Results.Ok(ToDetails(await service.GetVersionedAsync(id, cancellationToken)));
        }
        catch (ProductionConcurrencyException exception)
        {
            return Results.Conflict(new { code = "project.concurrency_conflict", message = exception.Message });
        }
        catch (ProductionApplicationException exception) when (exception.Code == "project.not_found")
        {
            return Results.NotFound(new { code = exception.Code, message = exception.Message });
        }
        catch (ProductionDomainException exception)
        {
            return Results.Conflict(new { code = exception.Code, message = exception.Message });
        }
    }

    private static Task<IResult> ArchiveAsync(string projectId, HttpRequest httpRequest, ProductionProjectService service, CancellationToken cancellationToken)
        => ChangeStatusAsync(projectId, httpRequest, service, cancellationToken);

    private static async Task<IResult> ChangeStatusAsync(string projectId, HttpRequest httpRequest, ProductionProjectService service, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        if (!TryGetVersion(httpRequest, null, out long version))
            return Results.BadRequest(new { code = "project.version.required" });
        try
        {
            await service.ArchiveAsync(id, version, cancellationToken);
            return Results.Ok(ToDetails(await service.GetVersionedAsync(id, cancellationToken)));
        }
        catch (ProductionConcurrencyException exception)
        {
            return Results.Conflict(new { code = "project.concurrency_conflict", message = exception.Message });
        }
        catch (ProductionApplicationException exception) when (exception.Code == "project.not_found")
        {
            return Results.NotFound(new { code = exception.Code, message = exception.Message });
        }
        catch (ProductionDomainException exception)
        {
            return Results.Conflict(new { code = exception.Code, message = exception.Message });
        }
    }


    private static async Task<IResult> CreateSceneAsync(string projectId, CreateSceneRequest request, HttpRequest httpRequest,
        ProductionWorkspaceService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        if (!TryGetVersion(httpRequest, request.Version, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        try
        {
            await service.AddSceneAsync(id, request.Name, version, cancellationToken);
            return Results.Ok(ToDetails(await projects.GetVersionedAsync(id, cancellationToken)));
        }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.ValidationProblem(new Dictionary<string, string[]> { ["scene"] = [ex.Message] }, extensions: new Dictionary<string, object?> { ["code"] = ex.Code }); }
    }

    private static async Task<IResult> UpdateSceneAsync(string projectId, string sceneId, UpdateSceneRequest request, HttpRequest httpRequest,
        ProductionWorkspaceService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseSceneId(sceneId, out SceneId sid)) return Results.BadRequest(new { code = "scene.id.invalid" });
        if (!TryGetVersion(httpRequest, request.Version, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        try
        {
            await service.UpdateSceneAsync(id, sid, request.Name, request.Description, version, cancellationToken);
            return Results.Ok(ToDetails(await projects.GetVersionedAsync(id, cancellationToken)));
        }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.ValidationProblem(new Dictionary<string, string[]> { ["scene"] = [ex.Message] }, extensions: new Dictionary<string, object?> { ["code"] = ex.Code }); }
    }

    private static Task<IResult> MoveSceneAsync(string projectId, string sceneId, MoveItemRequest request, HttpRequest httpRequest,
        ProductionWorkspaceService service, ProductionProjectService projects, CancellationToken cancellationToken)
        => ChangeSceneOrderAsync(projectId, sceneId, request, httpRequest, service, projects, cancellationToken);

    private static async Task<IResult> ChangeSceneOrderAsync(string projectId, string sceneId, MoveItemRequest request, HttpRequest httpRequest,
        ProductionWorkspaceService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseSceneId(sceneId, out SceneId sid)) return Results.BadRequest(new { code = "scene.id.invalid" });
        if (!TryGetVersion(httpRequest, request.Version, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        try { await service.MoveSceneAsync(id, sid, request.Order, version, cancellationToken); return Results.Ok(ToDetails(await projects.GetVersionedAsync(id, cancellationToken))); }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.Conflict(new { code = ex.Code, message = ex.Message }); }
    }

    private static async Task<IResult> ArchiveSceneAsync(string projectId, string sceneId, HttpRequest httpRequest,
        ProductionWorkspaceService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseSceneId(sceneId, out SceneId sid)) return Results.BadRequest(new { code = "scene.id.invalid" });
        if (!TryGetVersion(httpRequest, null, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        try { await service.ArchiveSceneAsync(id, sid, version, cancellationToken); return Results.Ok(ToDetails(await projects.GetVersionedAsync(id, cancellationToken))); }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.Conflict(new { code = ex.Code, message = ex.Message }); }
    }

    private static async Task<IResult> CreateShotAsync(string projectId, string sceneId, CreateShotRequest request, HttpRequest httpRequest,
        ProductionWorkspaceService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseSceneId(sceneId, out SceneId sid)) return Results.BadRequest(new { code = "scene.id.invalid" });
        if (!TryGetVersion(httpRequest, request.Version, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        try { await service.AddShotAsync(id, sid, request.Name, version, cancellationToken); return Results.Ok(ToDetails(await projects.GetVersionedAsync(id, cancellationToken))); }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.ValidationProblem(new Dictionary<string, string[]> { ["shot"] = [ex.Message] }, extensions: new Dictionary<string, object?> { ["code"] = ex.Code }); }
    }

    private static async Task<IResult> UpdateShotAsync(string projectId, string sceneId, string shotId, UpdateShotRequest request, HttpRequest httpRequest,
        ProductionWorkspaceService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseSceneId(sceneId, out SceneId sid) || !TryParseShotId(shotId, out ShotId shid))
            return Results.BadRequest(new { code = "shot.id.invalid" });
        if (!TryGetVersion(httpRequest, request.Version, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        try
        {
            await service.UpdateShotAsync(id, sid, shid, request.Name, request.CreativeBrief, request.Prompt,
                request.NegativePrompt, request.DurationMilliseconds, request.ClearDuration, version, cancellationToken);
            return Results.Ok(ToDetails(await projects.GetVersionedAsync(id, cancellationToken)));
        }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.ValidationProblem(new Dictionary<string, string[]> { ["shot"] = [ex.Message] }, extensions: new Dictionary<string, object?> { ["code"] = ex.Code }); }
    }

    private static async Task<IResult> MoveShotAsync(string projectId, string sceneId, string shotId, MoveItemRequest request, HttpRequest httpRequest,
        ProductionWorkspaceService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseSceneId(sceneId, out SceneId sid) || !TryParseShotId(shotId, out ShotId shid))
            return Results.BadRequest(new { code = "shot.id.invalid" });
        if (!TryGetVersion(httpRequest, request.Version, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        try { await service.MoveShotAsync(id, sid, shid, request.Order, version, cancellationToken); return Results.Ok(ToDetails(await projects.GetVersionedAsync(id, cancellationToken))); }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.Conflict(new { code = ex.Code, message = ex.Message }); }
    }

    private static async Task<IResult> ArchiveShotAsync(string projectId, string sceneId, string shotId, HttpRequest httpRequest,
        ProductionWorkspaceService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseSceneId(sceneId, out SceneId sid) || !TryParseShotId(shotId, out ShotId shid))
            return Results.BadRequest(new { code = "shot.id.invalid" });
        if (!TryGetVersion(httpRequest, null, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        try { await service.ArchiveShotAsync(id, sid, shid, version, cancellationToken); return Results.Ok(ToDetails(await projects.GetVersionedAsync(id, cancellationToken))); }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.Conflict(new { code = ex.Code, message = ex.Message }); }
    }

    private static bool TryParseId(string value, out ProjectId id)
    {
        bool valid = Guid.TryParseExact(value, "N", out Guid guid) || Guid.TryParse(value, out guid);
        id = valid ? new ProjectId(guid) : default;
        return valid && !id.IsEmpty;
    }

    private static bool TryParseSceneId(string value, out SceneId id)
    {
        bool valid = Guid.TryParseExact(value, "N", out Guid guid) || Guid.TryParse(value, out guid);
        id = valid ? new SceneId(guid) : default;
        return valid && !id.IsEmpty;
    }

    private static bool TryParseShotId(string value, out ShotId id)
    {
        bool valid = Guid.TryParseExact(value, "N", out Guid guid) || Guid.TryParse(value, out guid);
        id = valid ? new ShotId(guid) : default;
        return valid && !id.IsEmpty;
    }

    private static bool TryGetVersion(HttpRequest request, long? bodyVersion, out long version)
    {
        string header = request.Headers["If-Match"].ToString().Trim().Trim('"');
        if (long.TryParse(header, out version)) return version > 0;
        version = bodyVersion.GetValueOrDefault();
        return version > 0;
    }

    private static ProjectSummary ToSummary(ProductionProjectRecord record)
        => new(record.Project.Id.ToString(), record.Project.Name, record.Project.Description, record.Project.Status.ToString(),
            record.Project.CreatedUtc, record.Project.UpdatedUtc, record.Project.Scenes.Count,
            record.Project.Scenes.Sum(scene => scene.Shots.Count), record.Project.Assets.Count, record.Project.GenerationJobs.Count, record.Version, record.Project.CanRestore);

    private static ProjectDetails ToDetails(ProductionProjectRecord record)
        => new(ToSummary(record), record.Project.Scenes.Select(scene =>
            new SceneSummary(scene.Id.ToString(), scene.Name, scene.Description, scene.Order, scene.Status.ToString(), scene.Shots.Select(shot =>
                new ShotSummary(shot.Id.ToString(), shot.Name, shot.CreativeBrief, shot.Prompt, shot.NegativePrompt,
                    shot.DurationMilliseconds, shot.Order, shot.Status.ToString())).ToArray())).ToArray());

    public sealed record CreateProjectRequest(string Name, string? Description);
    public sealed record UpdateProjectRequest(string? Name, string? Description, long? Version);
    public sealed record VersionRequest(long? Version);
    public sealed record CreateSceneRequest(string Name, long? Version);
    public sealed record UpdateSceneRequest(string? Name, string? Description, long? Version);
    public sealed record CreateShotRequest(string Name, long? Version);
    public sealed record UpdateShotRequest(string? Name, string? CreativeBrief, string? Prompt, string? NegativePrompt, int? DurationMilliseconds, bool ClearDuration, long? Version);
    public sealed record MoveItemRequest(int Order, long? Version);
    public sealed record ProjectSummary(string Id, string Name, string Description, string Status, DateTimeOffset CreatedUtc,
        DateTimeOffset UpdatedUtc, int SceneCount, int ShotCount, int AssetCount, int GenerationCount, long Version, bool CanRestore);
    public sealed record ProjectDetails(ProjectSummary Project, SceneSummary[] Scenes);
    public sealed record SceneSummary(string Id, string Name, string Description, int Order, string Status, ShotSummary[] Shots)
    { public int ShotCount => Shots.Length; }
    public sealed record ShotSummary(string Id, string Name, string CreativeBrief, string Prompt, string NegativePrompt, int? DurationMilliseconds, int Order, string Status);
}
