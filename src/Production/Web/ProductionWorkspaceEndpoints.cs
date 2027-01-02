using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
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
        group.MapGet("/{projectId}/export", ExportArchiveAsync);
        group.MapPost("/import", ImportArchiveAsync);
        group.MapPut("/{projectId}", UpdateAsync);
        group.MapPost("/{projectId}/archive", ArchiveAsync);
        group.MapPost("/{projectId}/restore", RestoreAsync);
        group.MapPost("/{projectId}/assets", RegisterOutputAssetAsync);
        group.MapPost("/{projectId}/media", ImportMediaAsync);
        group.MapGet("/{projectId}/assets", ListAssetsAsync);
        group.MapGet("/{projectId}/assets/duplicates", FindDuplicateAssetsAsync);
        group.MapGet("/{projectId}/assets/integrity", InspectAssetIntegrityAsync);
        group.MapDelete("/{projectId}/assets/{assetId}", RemoveAssetAsync);
        group.MapGet("/{projectId}/assets/{assetId}/content", GetAssetContentAsync);
        group.MapPost("/{projectId}/generation-jobs", CreateGenerationJobAsync);
        group.MapGet("/{projectId}/generation-jobs", ListGenerationJobsAsync);
        group.MapGet("/{projectId}/generation-jobs/{jobId}", GetGenerationJobAsync);
        group.MapPost("/{projectId}/generation-jobs/{jobId}/dispatch", SetDispatchReferenceAsync);
        group.MapPost("/{projectId}/generation-jobs/{jobId}/start", StartGenerationJobAsync);
        group.MapPost("/{projectId}/generation-jobs/{jobId}/progress", ReportGenerationProgressAsync);
        group.MapPost("/{projectId}/generation-jobs/{jobId}/complete", CompleteGenerationJobAsync);
        group.MapPost("/{projectId}/generation-jobs/{jobId}/fail", FailGenerationJobAsync);
        group.MapPost("/{projectId}/generation-jobs/{jobId}/cancel", CancelGenerationJobAsync);
        group.MapPost("/{projectId}/scenes", CreateSceneAsync);
        group.MapPut("/{projectId}/scenes/{sceneId}", UpdateSceneAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/move", MoveSceneAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/archive", ArchiveSceneAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/shots", CreateShotAsync);
        group.MapPut("/{projectId}/scenes/{sceneId}/shots/{shotId}", UpdateShotAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/shots/{shotId}/move", MoveShotAsync);
        group.MapPost("/{projectId}/scenes/{sceneId}/shots/{shotId}/archive", ArchiveShotAsync);
        group.MapDelete("/{projectId}/scenes/{sceneId}/shots/{shotId}/assets/{assetId}", DetachShotAssetAsync);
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

    private static async Task<IResult> ExportArchiveAsync(string projectId, ProductionArchiveService archives, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        try
        {
            string temporaryPath = Path.Combine(Path.GetTempPath(), "pas-export-" + Guid.NewGuid().ToString("N") + ".pasprod");
            FileStream output = new(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
            try
            {
                await archives.ExportAsync(id, output, cancellationToken);
                await output.FlushAsync(cancellationToken);
                output.Position = 0;
                return Results.File(output, "application/vnd.pas.production+zip", id + ".pasprod");
            }
            catch
            {
                await output.DisposeAsync();
                throw;
            }
        }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found")
        {
            return Results.NotFound(new { code = ex.Code, message = ex.Message });
        }
        catch (ProductionArchiveException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity,
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code });
        }
        catch (ProductionMediaStorageException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity,
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code });
        }
    }

    private static async Task<IResult> ImportArchiveAsync(HttpRequest request, ProductionArchiveService archives,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength is > ProductionArchiveService.MaximumArchiveLength)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        IHttpMaxRequestBodySizeFeature sizeFeature = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false })
            sizeFeature.MaxRequestBodySize = ProductionArchiveService.MaximumArchiveLength;
        if (!string.IsNullOrWhiteSpace(request.ContentType)
            && !request.ContentType.StartsWith("application/zip", StringComparison.OrdinalIgnoreCase)
            && !request.ContentType.StartsWith("application/vnd.pas.production+zip", StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { code = "archive.content_type.invalid", message = "Upload a .pasprod or ZIP archive as the raw request body." });

        string temporaryPath = Path.Combine(Path.GetTempPath(), "pas-import-" + Guid.NewGuid().ToString("N") + ".pasprod");
        try
        {
            await using FileStream spool = new(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
            byte[] buffer = new byte[81920];
            long total = 0;
            while (true)
            {
                int read = await request.Body.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                if (read == 0) break;
                total = checked(total + read);
                if (total > ProductionArchiveService.MaximumArchiveLength)
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                await spool.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
            if (total == 0) return Results.BadRequest(new { code = "archive.empty" });
            spool.Position = 0;
            ProductionProjectRecord imported = await archives.ImportAsync(spool, cancellationToken);
            return Results.Created($"/api/production/projects/{imported.Project.Id}", ToSummary(imported));
        }
        catch (ProductionApplicationException ex) when (ex.Code == "project.duplicate")
        {
            return Results.Conflict(new { code = ex.Code, message = ex.Message });
        }
        catch (ProductionArchiveException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity,
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code });
        }
        catch (ProductionMediaStorageException ex)
        {
            int status = ex.Code switch
            {
                "media.file.too_large" => StatusCodes.Status413PayloadTooLarge,
                "media.storage.disk_full" => StatusCodes.Status507InsufficientStorage,
                "media.storage.write_failed" or "media.rollback.failed" => StatusCodes.Status500InternalServerError,
                "media.storage.idempotency_conflict" => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status422UnprocessableEntity
            };
            return Results.Problem(ex.Message, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = ex.Code });
        }
        catch (InvalidDataException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity,
                extensions: new Dictionary<string, object?> { ["code"] = "archive.zip.invalid" });
        }
        catch (IOException)
        {
            return Results.Problem("PAS could not buffer or read the production archive. Check free space and permissions on the operating-system temporary storage volume, then retry.",
                statusCode: StatusCodes.Status507InsufficientStorage,
                extensions: new Dictionary<string, object?> { ["code"] = "archive.spool.unavailable" });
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

    private static async Task<IResult> RegisterOutputAssetAsync(string projectId, RegisterOutputAssetRequest request,
        HttpRequest httpRequest, ProductionGenerationService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        if (!TryGetVersion(httpRequest, request.Version, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        if (!Enum.IsDefined(typeof(AssetMediaKind), request.MediaKind))
            return Results.BadRequest(new { code = "asset.media_kind.invalid" });
        if (!Guid.TryParse(request.JobId, out Guid sourceJobGuid) || sourceJobGuid == Guid.Empty)
            return Results.BadRequest(new { code = "generation.id.invalid" });
        try
        {
            ProductionAsset asset = await service.RegisterOutputAssetAsync(id, (AssetMediaKind)request.MediaKind,
                request.StorageKey, request.FileName ?? "", request.MediaType ?? "", request.Sha256 ?? "",
                new GenerationJobId(sourceJobGuid),
                version, cancellationToken);
            ProductionProjectRecord record = await projects.GetVersionedAsync(id, cancellationToken);
            return Results.Created($"/api/production/projects/{id}/assets/{asset.Id}",
                new AssetSummary(asset.Id.ToString(), asset.MediaKind.ToString(), asset.Origin.ToString(),
                    asset.StorageKey, asset.FileName, asset.MediaType, asset.Sha256, asset.SourceGenerationJobId?.ToString(),
                    asset.CreatedUtc, record.Version));
        }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.ValidationProblem(new Dictionary<string, string[]> { ["asset"] = [ex.Message] }, extensions: new Dictionary<string, object?> { ["code"] = ex.Code }); }
    }

    private static async Task<IResult> ImportMediaAsync(string projectId, HttpRequest httpRequest,
        ProductionAssetService assets, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        if (!TryGetVersion(httpRequest, null, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        if (!httpRequest.HasFormContentType) return Results.BadRequest(new { code = "media.form.required" });
        IFormCollection form;
        try
        {
            form = await httpRequest.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            return Results.BadRequest(new { code = "media.form.invalid", message = "The multipart upload form is malformed." });
        }
        catch (IOException)
        {
            return Results.Problem("PAS could not buffer the multipart upload. Check free space and permissions on the operating-system temporary storage volume, then retry.",
                statusCode: StatusCodes.Status507InsufficientStorage,
                extensions: new Dictionary<string, object?> { ["code"] = "media.upload_buffer.unavailable" });
        }
        IFormFile file = form.Files.GetFile("file");
        if (file is null || file.Length == 0) return Results.BadRequest(new { code = "media.file.required" });
        if (file.Length > IProductionMediaStorage.MaximumFileLength)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        SceneId? sceneId = null;
        ShotId? shotId = null;
        if (!string.IsNullOrWhiteSpace(form["sceneId"]))
        {
            if (!TryParseSceneId(form["sceneId"], out SceneId parsedScene)) return Results.BadRequest(new { code = "scene.id.invalid" });
            sceneId = parsedScene;
        }
        if (!string.IsNullOrWhiteSpace(form["shotId"]))
        {
            if (!TryParseShotId(form["shotId"], out ShotId parsedShot)) return Results.BadRequest(new { code = "shot.id.invalid" });
            shotId = parsedShot;
        }
        ShotAssetUsage usage = ShotAssetUsage.Reference;
        if (!string.IsNullOrWhiteSpace(form["usage"]))
        {
            if (!Enum.TryParse(form["usage"].ToString(), ignoreCase: true, out usage) || !Enum.IsDefined(typeof(ShotAssetUsage), usage))
                return Results.BadRequest(new { code = "asset.usage.invalid" });
        }
        try
        {
            await using Stream input = file.OpenReadStream();
            ProductionAsset asset = await assets.ImportAsync(id, input, file.FileName, sceneId, shotId, usage, version, cancellationToken);
            ProductionProjectRecord record = await projects.GetVersionedAsync(id, cancellationToken);
            return Results.Created($"/api/production/projects/{id}/assets/{asset.Id}/content",
                new AssetSummary(asset.Id.ToString(), asset.MediaKind.ToString(), asset.Origin.ToString(), asset.StorageKey,
                    asset.FileName, asset.MediaType, asset.Sha256, asset.SourceGenerationJobId?.ToString(), asset.CreatedUtc, record.Version));
        }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "asset.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.ValidationProblem(new Dictionary<string, string[]> { ["asset"] = [ex.Message] }, extensions: new Dictionary<string, object?> { ["code"] = ex.Code }); }
        catch (ProductionMediaStorageException ex)
        {
            int status = ex.Code switch
            {
                "media.file.too_large" => StatusCodes.Status413PayloadTooLarge,
                "media.storage.disk_full" => StatusCodes.Status507InsufficientStorage,
                "media.storage.write_failed" or "media.rollback.failed" => StatusCodes.Status500InternalServerError,
                "media.storage.idempotency_conflict" => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };
            return Results.Problem(ex.Message, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = ex.Code });
        }
    }

    private static async Task<IResult> ListAssetsAsync(string projectId, ProductionAssetService assets,
        CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        try
        {
            var items = await assets.ListAsync(id, cancellationToken);
            return Results.Ok(items.Select(asset => new ProjectAssetSummary(asset.Id.ToString(), asset.MediaKind.ToString(),
                asset.Origin.ToString(), asset.FileName, asset.MediaType, asset.Sha256,
                asset.SourceGenerationJobId?.ToString(), asset.CreatedUtc,
                $"/api/production/projects/{id}/assets/{asset.Id}/content")));
        }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
    }

    private static async Task<IResult> InspectAssetIntegrityAsync(string projectId,
        ProductionAssetIntegrityService integrity, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        try
        {
            ProductionAssetIntegrityReport report = await integrity.InspectProjectAsync(id, cancellationToken);
            return Results.Ok(report);
        }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
    }

    private static async Task<IResult> FindDuplicateAssetsAsync(string projectId, ProductionAssetService assets,
        CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        try
        {
            var groups = await assets.FindDuplicatesAsync(id, cancellationToken);
            return Results.Ok(groups.Select(group => group.Select(asset => new
            {
                id = asset.Id.ToString(), fileName = asset.FileName, mediaType = asset.MediaType,
                mediaKind = asset.MediaKind.ToString(), sha256 = asset.Sha256, createdUtc = asset.CreatedUtc,
                contentUrl = $"/api/production/projects/{id}/assets/{asset.Id}/content"
            })));
        }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
    }

    private static async Task<IResult> RemoveAssetAsync(string projectId, string assetId, HttpRequest httpRequest,
        ProductionAssetService assets, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !Guid.TryParse(assetId, out Guid assetGuid) || assetGuid == Guid.Empty)
            return Results.BadRequest(new { code = "asset.id.invalid" });
        if (!TryGetVersion(httpRequest, null, out long version))
            return Results.BadRequest(new { code = "project.version.required", message = "Supply the current project version in If-Match." });
        try
        {
            await assets.RemoveAsync(id, new AssetId(assetGuid), version, cancellationToken);
            ProductionProjectRecord updated = await projects.GetVersionedAsync(id, cancellationToken);
            return Results.Ok(new { removed = assetId, projectVersion = updated.Version });
        }
        catch (ProductionConcurrencyException ex)
        { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code is "project.not_found" or "asset.not_found")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) when (ex.Code == "project.asset.not_found")
        { return Results.NotFound(new { code = "asset.not_found", message = ex.Message }); }
        catch (ProductionDomainException ex) when (ex.Code == "project.asset.in_use")
        { return Results.Conflict(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex)
        { return Results.Conflict(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionMediaStorageException ex) when (ex.Code == "media.delete.deferred")
        { return Results.Ok(new { removed = assetId, cleanupDeferred = true, code = ex.Code, message = ex.Message }); }
    }

    private static async Task<IResult> DetachShotAssetAsync(string projectId, string sceneId, string shotId,
        string assetId, string? usage, HttpRequest httpRequest, ProductionWorkspaceService workspace,
        ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseSceneId(sceneId, out SceneId sid)
            || !TryParseShotId(shotId, out ShotId shid) || !Guid.TryParse(assetId, out Guid assetGuid) || assetGuid == Guid.Empty)
            return Results.BadRequest(new { code = "asset.id.invalid" });
        if (!Enum.TryParse(usage, true, out ShotAssetUsage parsedUsage) || !Enum.IsDefined(parsedUsage))
            return Results.BadRequest(new { code = "asset.usage.invalid", message = "Specify the shot asset usage to detach." });
        if (!TryGetVersion(httpRequest, null, out long version))
            return Results.BadRequest(new { code = "project.version.required" });
        try
        {
            await workspace.DetachAssetAsync(id, sid, shid, new AssetId(assetGuid), parsedUsage, version, cancellationToken);
            ProductionProjectRecord record = await projects.GetVersionedAsync(id, cancellationToken);
            return Results.Ok(new { detached = assetId, projectVersion = record.Version });
        }
        catch (ProductionConcurrencyException ex)
        { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) when (ex.Code is "project.scene.not_found" or "project.shot.not_found" or "project.asset.not_found")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex)
        { return Results.Conflict(new { code = ex.Code, message = ex.Message }); }
    }

    private static async Task<IResult> GetAssetContentAsync(string projectId, string assetId,
        ProductionAssetService assets, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !Guid.TryParse(assetId, out Guid assetGuid) || assetGuid == Guid.Empty)
            return Results.BadRequest(new { code = "asset.id.invalid" });
        try
        {
            AssetId aid = new(assetGuid);
            ProductionAsset asset = await assets.GetAsync(id, aid, cancellationToken);
            Stream content = await assets.OpenReadAsync(id, aid, cancellationToken);
            return Results.File(content, asset.MediaType, enableRangeProcessing: true);
        }
        catch (ProductionApplicationException ex) when (ex.Code is "project.not_found" or "asset.not_found")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionMediaStorageException ex) when (ex.Code is "media.file.missing" or "media.storage_key.invalid")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
    }

    private static async Task<IResult> CreateGenerationJobAsync(string projectId, CreateGenerationJobRequest request,
        HttpRequest httpRequest, ProductionGenerationService service, ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id)) return Results.BadRequest(new { code = "project.id.invalid" });
        if (!TryGetVersion(httpRequest, request.Version, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        SceneId? sceneId = null;
        ShotId? shotId = null;
        if (!string.IsNullOrWhiteSpace(request.SceneId))
        {
            if (!TryParseSceneId(request.SceneId, out SceneId parsedScene)) return Results.BadRequest(new { code = "scene.id.invalid" });
            sceneId = parsedScene;
        }
        if (!string.IsNullOrWhiteSpace(request.ShotId))
        {
            if (!TryParseShotId(request.ShotId, out ShotId parsedShot)) return Results.BadRequest(new { code = "shot.id.invalid" });
            shotId = parsedShot;
        }
        try
        {
            ProductionGenerationJob job = await service.CreateAsync(id, request.EngineKey, request.Prompt ?? "",
                request.NegativePrompt ?? "", request.Settings ?? new Dictionary<string, string>(),
                sceneId, shotId, version, cancellationToken);
            ProductionProjectRecord record = await projects.GetVersionedAsync(id, cancellationToken);
            return Results.Created($"/api/production/projects/{id}/generation-jobs/{job.Id}", ToJob(job, record.Version));
        }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.ValidationProblem(new Dictionary<string, string[]> { ["generation"] = [ex.Message] }, extensions: new Dictionary<string, object?> { ["code"] = ex.Code }); }
    }

    private static async Task<IResult> ListGenerationJobsAsync(string projectId, string? sceneId, string? shotId,
        string? status, string? search, int? offset, int? limit, ProductionGenerationHistoryService history,
        CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id))
            return Results.BadRequest(new { code = "project.id.invalid" });

        SceneId? sceneFilter = null;
        ShotId? shotFilter = null;
        if (!string.IsNullOrWhiteSpace(sceneId))
        {
            if (!TryParseSceneId(sceneId, out SceneId parsedScene))
                return Results.BadRequest(new { code = "scene.id.invalid" });
            sceneFilter = parsedScene;
        }
        if (!string.IsNullOrWhiteSpace(shotId))
        {
            if (!TryParseShotId(shotId, out ShotId parsedShot))
                return Results.BadRequest(new { code = "shot.id.invalid" });
            shotFilter = parsedShot;
        }

        GenerationJobStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse(status, true, out GenerationJobStatus parsedStatus) || !Enum.IsDefined(parsedStatus))
                return Results.BadRequest(new { code = "generation.status.invalid" });
            statusFilter = parsedStatus;
        }

        string query = search?.Trim() ?? "";
        if (query.Length > 200)
            return Results.BadRequest(new { code = "generation.search.too_long" });

        int start = offset ?? 0;
        int pageSize = limit ?? 25;
        if (start is < 0 or > 1_000_000 || pageSize is < 1 or > 100)
            return Results.BadRequest(new { code = "generation.page.invalid", message = "Offset must be between 0 and 1,000,000 and limit between 1 and 100." });

        try
        {
            ProductionGenerationHistoryPage result = await history.ListAsync(id,
                new ProductionGenerationHistoryQuery(sceneFilter, shotFilter, statusFilter, query, start, pageSize),
                cancellationToken);
            GenerationJobSummary[] page = result.Jobs.Select(job => ToJob(job, result.ProjectVersion)).ToArray();
            return Results.Ok(new GenerationJobPage(id.ToString(), result.ProjectVersion, result.Total,
                result.Offset, result.Limit, page));
        }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found")
        {
            return Results.NotFound(new { code = ex.Code, message = ex.Message });
        }
    }

    private static async Task<IResult> GetGenerationJobAsync(string projectId, string jobId,
        ProductionProjectService projects, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseJobId(jobId, out GenerationJobId jid))
            return Results.BadRequest(new { code = "generation.id.invalid" });
        try
        {
            ProductionProjectRecord record = await projects.GetVersionedAsync(id, cancellationToken);
            ProductionGenerationJob job = record.Project.FindJob(jid);
            return Results.Ok(ToJob(job, record.Version));
        }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) when (ex.Code == "project.generation.not_found")
        { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
    }

    private static Task<IResult> SetDispatchReferenceAsync(string projectId, string jobId, DispatchReferenceRequest request,
        HttpRequest httpRequest, ProductionGenerationService service, ProductionProjectService projects, CancellationToken cancellationToken)
        => MutateGenerationAsync(projectId, jobId, httpRequest, projects,
            (id, jid, version, token) => service.SetDispatchReferenceAsync(id, jid, request.DispatchReference, version, token), cancellationToken);

    private static Task<IResult> StartGenerationJobAsync(string projectId, string jobId, HttpRequest httpRequest,
        ProductionGenerationService service, ProductionProjectService projects, CancellationToken cancellationToken)
        => MutateGenerationAsync(projectId, jobId, httpRequest, projects, service.StartAsync, cancellationToken);

    private static Task<IResult> ReportGenerationProgressAsync(string projectId, string jobId, ProgressRequest request,
        HttpRequest httpRequest, ProductionGenerationService service, ProductionProjectService projects, CancellationToken cancellationToken)
        => MutateGenerationAsync(projectId, jobId, httpRequest, projects,
            (id, jid, version, token) => service.ReportProgressAsync(id, jid, request.Progress, version, token), cancellationToken);

    private static Task<IResult> CompleteGenerationJobAsync(string projectId, string jobId, CompleteGenerationRequest request,
        HttpRequest httpRequest, ProductionGenerationService service, ProductionProjectService projects, CancellationToken cancellationToken)
        => MutateGenerationAsync(projectId, jobId, httpRequest, projects,
            (id, jid, version, token) => service.CompleteAsync(id, jid,
                (request.OutputAssetIds ?? []).Select(value => Guid.TryParse(value, out Guid guid) ? new AssetId(guid) : default),
                version, token), cancellationToken);

    private static Task<IResult> FailGenerationJobAsync(string projectId, string jobId, FailGenerationRequest request,
        HttpRequest httpRequest, ProductionGenerationService service, ProductionProjectService projects, CancellationToken cancellationToken)
        => MutateGenerationAsync(projectId, jobId, httpRequest, projects,
            (id, jid, version, token) => service.FailAsync(id, jid, request.ErrorCode, request.ErrorMessage ?? "", version, token), cancellationToken);

    private static Task<IResult> CancelGenerationJobAsync(string projectId, string jobId, HttpRequest httpRequest,
        ProductionGenerationService service, ProductionProjectService projects, CancellationToken cancellationToken)
        => MutateGenerationAsync(projectId, jobId, httpRequest, projects, service.CancelAsync, cancellationToken);

    private static async Task<IResult> MutateGenerationAsync(string projectId, string jobId, HttpRequest httpRequest,
        ProductionProjectService projects,
        Func<ProjectId, GenerationJobId, long, CancellationToken, Task> mutation, CancellationToken cancellationToken)
    {
        if (!TryParseId(projectId, out ProjectId id) || !TryParseJobId(jobId, out GenerationJobId jid))
            return Results.BadRequest(new { code = "generation.id.invalid" });
        if (!TryGetVersion(httpRequest, null, out long version)) return Results.BadRequest(new { code = "project.version.required" });
        try
        {
            // The delegate performs the aggregate mutation and optimistic save. Resolve the new version afterwards.
            await mutation(id, jid, version, cancellationToken);
            ProductionProjectRecord record = await projects.GetVersionedAsync(id, cancellationToken);
            return Results.Ok(ToJob(record.Project.FindJob(jid), record.Version));
        }
        catch (ProductionConcurrencyException ex) { return Results.Conflict(new { code = "project.concurrency_conflict", message = ex.Message }); }
        catch (ProductionApplicationException ex) when (ex.Code == "project.not_found") { return Results.NotFound(new { code = ex.Code, message = ex.Message }); }
        catch (ProductionDomainException ex) { return Results.Conflict(new { code = ex.Code, message = ex.Message }); }
    }

    private static GenerationJobSummary ToJob(ProductionGenerationJob job, long version)
        => new(job.Id.ToString(), job.ProjectId.ToString(), job.SceneId?.ToString(), job.ShotId?.ToString(),
            job.EngineKey, job.Prompt, job.NegativePrompt, job.Settings, job.OutputAssetIds.Select(id => id.ToString()).ToArray(),
            job.Status.ToString(), job.Progress, job.DispatchReference, job.ErrorCode, job.ErrorMessage,
            job.CreatedUtc, job.StartedUtc, job.UpdatedUtc, job.FinishedUtc, version);

    private static bool TryParseJobId(string value, out GenerationJobId id)
    {
        bool valid = Guid.TryParseExact(value, "N", out Guid guid) || Guid.TryParse(value, out guid);
        id = valid ? new GenerationJobId(guid) : default;
        return valid && !id.IsEmpty;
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
                    shot.DurationMilliseconds, shot.Order, shot.Status.ToString(),
                    shot.Assets.Select(link => new ShotAssetSummary(link.AssetId.ToString(), link.Usage.ToString(), link.Order)).ToArray())).ToArray())).ToArray(),
            Array.Empty<GenerationJobSummary>(), // History is loaded through the bounded, filterable history endpoint.
            record.Project.Assets.OrderByDescending(asset => asset.CreatedUtc).Select(asset =>
                new ProjectAssetSummary(asset.Id.ToString(), asset.MediaKind.ToString(), asset.Origin.ToString(),
                    asset.FileName, asset.MediaType, asset.Sha256, asset.SourceGenerationJobId?.ToString(),
                    asset.CreatedUtc, $"/api/production/projects/{record.Project.Id}/assets/{asset.Id}/content")).ToArray());

    public sealed record CreateProjectRequest(string Name, string? Description);
    public sealed record UpdateProjectRequest(string? Name, string? Description, long? Version);
    public sealed record VersionRequest(long? Version);
    public sealed record CreateSceneRequest(string Name, long? Version);
    public sealed record UpdateSceneRequest(string? Name, string? Description, long? Version);
    public sealed record CreateShotRequest(string Name, long? Version);
    public sealed record UpdateShotRequest(string? Name, string? CreativeBrief, string? Prompt, string? NegativePrompt, int? DurationMilliseconds, bool ClearDuration, long? Version);
    public sealed record RegisterOutputAssetRequest(int MediaKind, string JobId, string StorageKey, string? FileName, string? MediaType, string? Sha256, long? Version);
    public sealed record CreateGenerationJobRequest(string EngineKey, string? Prompt, string? NegativePrompt,
        Dictionary<string, string>? Settings, string? SceneId, string? ShotId, long? Version);
    public sealed record DispatchReferenceRequest(string DispatchReference);
    public sealed record ProgressRequest(int Progress);
    public sealed record CompleteGenerationRequest(string[]? OutputAssetIds);
    public sealed record FailGenerationRequest(string ErrorCode, string? ErrorMessage);
    public sealed record AssetSummary(string Id, string MediaKind, string Origin, string StorageKey, string FileName,
        string MediaType, string Sha256, string? SourceGenerationJobId, DateTimeOffset CreatedUtc, long ProjectVersion);
    public sealed record GenerationJobSummary(string Id, string ProjectId, string? SceneId, string? ShotId,
        string EngineKey, string Prompt, string NegativePrompt, IReadOnlyDictionary<string, string> Settings,
        string[] OutputAssetIds, string Status, int Progress, string DispatchReference, string ErrorCode,
        string ErrorMessage, DateTimeOffset CreatedUtc, DateTimeOffset? StartedUtc, DateTimeOffset UpdatedUtc,
        DateTimeOffset? FinishedUtc, long ProjectVersion);
    public sealed record GenerationJobPage(string ProjectId, long ProjectVersion, int Total, int Offset, int Limit,
        GenerationJobSummary[] Jobs);
    public sealed record MoveItemRequest(int Order, long? Version);
    public sealed record ProjectSummary(string Id, string Name, string Description, string Status, DateTimeOffset CreatedUtc,
        DateTimeOffset UpdatedUtc, int SceneCount, int ShotCount, int AssetCount, int GenerationCount, long Version, bool CanRestore);
    public sealed record ProjectDetails(ProjectSummary Project, SceneSummary[] Scenes, GenerationJobSummary[] GenerationJobs, ProjectAssetSummary[] Assets);
    public sealed record ProjectAssetSummary(string Id, string MediaKind, string Origin, string FileName,
        string MediaType, string Sha256, string? SourceGenerationJobId, DateTimeOffset CreatedUtc, string ContentUrl);
    public sealed record SceneSummary(string Id, string Name, string Description, int Order, string Status, ShotSummary[] Shots)
    { public int ShotCount => Shots.Length; }
    public sealed record ShotSummary(string Id, string Name, string CreativeBrief, string Prompt, string NegativePrompt, int? DurationMilliseconds, int Order, string Status, ShotAssetSummary[] Assets);
    public sealed record ShotAssetSummary(string AssetId, string Usage, int Order);
}
