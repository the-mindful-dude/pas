using System;
using System.Linq;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Studio.Production.Application;
using Studio.Production.Persistence;
using Studio.Production.Web;

namespace Studio.Tests;

/// <summary>Exercises the production hierarchy through real HTTP requests and the application/repository stack.</summary>
[TestFixture]
public sealed class ProductionWorkspaceHttpTests
{
    [Test]
    public async Task ProjectSceneShotWorkflowPersistsOverHttpAndEnforcesOwnershipAndVersions()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ApplicationName = typeof(ProductionWorkspaceEndpoints).Assembly.FullName
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<InMemoryProductionProjectRepository>();
        builder.Services.AddSingleton<IProductionProjectRepository>(services => services.GetRequiredService<InMemoryProductionProjectRepository>());
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services.AddSingleton<ProductionProjectService>();
        builder.Services.AddSingleton<ProductionWorkspaceService>();
        builder.Services.AddSingleton<ProductionGenerationService>();
        builder.Services.AddSingleton<ProductionGenerationHistoryService>();

        await using WebApplication app = builder.Build();
        app.MapProductionWorkspaceEndpoints();
        await app.StartAsync();

        try
        {
            string address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>().Addresses.Single();
            using HttpClient client = new() { BaseAddress = new Uri(address) };

            HttpResponseMessage createResponse = await client.PostAsJsonAsync("/api/production/projects",
                new { name = "HTTP production", description = "End-to-end hierarchy test" });
            Assert.That((int)createResponse.StatusCode, Is.EqualTo(201));
            JsonDocument created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
            string projectId = created.RootElement.GetProperty("id").GetString();
            long version = created.RootElement.GetProperty("version").GetInt64();

            HttpResponseMessage sceneResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes", HttpMethod.Post, version, new { name = "Opening" });
            Assert.That(sceneResponse.IsSuccessStatusCode, Is.True, await sceneResponse.Content.ReadAsStringAsync());
            JsonDocument sceneDetails = JsonDocument.Parse(await sceneResponse.Content.ReadAsStringAsync());
            version = sceneDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            JsonElement scene = sceneDetails.RootElement.GetProperty("scenes")[0];
            string sceneId = scene.GetProperty("id").GetString();

            HttpResponseMessage secondSceneResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes", HttpMethod.Post, version, new { name = "Finale" });
            Assert.That(secondSceneResponse.IsSuccessStatusCode, Is.True);
            JsonDocument secondSceneDetails = JsonDocument.Parse(await secondSceneResponse.Content.ReadAsStringAsync());
            version = secondSceneDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            string secondSceneId = secondSceneDetails.RootElement.GetProperty("scenes")[1].GetProperty("id").GetString();

            HttpResponseMessage editSceneResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}", HttpMethod.Put, version,
                new { name = "Opening sequence", description = "Exterior at sunrise." });
            Assert.That(editSceneResponse.IsSuccessStatusCode, Is.True);
            JsonDocument editedSceneDetails = JsonDocument.Parse(await editSceneResponse.Content.ReadAsStringAsync());
            version = editedSceneDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            Assert.That(FindScene(editedSceneDetails, sceneId).GetProperty("description").GetString(), Is.EqualTo("Exterior at sunrise."));

            HttpResponseMessage moveSceneResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{secondSceneId}/move", HttpMethod.Post, version, new { order = 0 });
            Assert.That(moveSceneResponse.IsSuccessStatusCode, Is.True);
            JsonDocument movedScenes = JsonDocument.Parse(await moveSceneResponse.Content.ReadAsStringAsync());
            version = movedScenes.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            Assert.That(movedScenes.RootElement.GetProperty("scenes")[0].GetProperty("id").GetString(), Is.EqualTo(secondSceneId));

            HttpResponseMessage shotResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots", HttpMethod.Post, version, new { name = "Establishing shot" });
            Assert.That(shotResponse.IsSuccessStatusCode, Is.True, await shotResponse.Content.ReadAsStringAsync());
            JsonDocument shotDetails = JsonDocument.Parse(await shotResponse.Content.ReadAsStringAsync());
            version = shotDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            string shotId = FindScene(shotDetails, sceneId).GetProperty("shots")[0].GetProperty("id").GetString();

            HttpResponseMessage editResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{shotId}", HttpMethod.Put, version,
                new { name = "Hero wide", creativeBrief = "Reveal the location at sunrise.", prompt = "cinematic sunrise", negativePrompt = "text, artifacts", durationMilliseconds = 8500, clearDuration = false });
            Assert.That(editResponse.IsSuccessStatusCode, Is.True, await editResponse.Content.ReadAsStringAsync());
            JsonDocument edited = JsonDocument.Parse(await editResponse.Content.ReadAsStringAsync());
            version = edited.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            JsonElement editedShot = FindScene(edited, sceneId).GetProperty("shots")[0];
            Assert.That(editedShot.GetProperty("name").GetString(), Is.EqualTo("Hero wide"));
            Assert.That(editedShot.GetProperty("creativeBrief").GetString(), Is.EqualTo("Reveal the location at sunrise."));
            Assert.That(editedShot.GetProperty("durationMilliseconds").GetInt32(), Is.EqualTo(8500));

            HttpResponseMessage staleMove = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{shotId}/move", HttpMethod.Post, version - 1, new { order = 0 });
            Assert.That((int)staleMove.StatusCode, Is.EqualTo(409));

            HttpResponseMessage secondShotResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots", HttpMethod.Post, version, new { name = "Close-up" });
            Assert.That(secondShotResponse.IsSuccessStatusCode, Is.True);
            JsonDocument secondShotDetails = JsonDocument.Parse(await secondShotResponse.Content.ReadAsStringAsync());
            version = secondShotDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            string secondShotId = FindScene(secondShotDetails, sceneId).GetProperty("shots")[1].GetProperty("id").GetString();

            HttpResponseMessage reorderResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{secondShotId}/move", HttpMethod.Post, version, new { order = 0 });
            Assert.That(reorderResponse.IsSuccessStatusCode, Is.True);
            JsonDocument reordered = JsonDocument.Parse(await reorderResponse.Content.ReadAsStringAsync());
            version = reordered.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            Assert.That(FindScene(reordered, sceneId).GetProperty("shots")[0].GetProperty("id").GetString(), Is.EqualTo(secondShotId));

            HttpResponseMessage archiveResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{shotId}/archive", HttpMethod.Post, version);
            Assert.That(archiveResponse.IsSuccessStatusCode, Is.True);
            JsonDocument archivedShot = JsonDocument.Parse(await archiveResponse.Content.ReadAsStringAsync());
            version = archivedShot.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            JsonElement archivedShotData = FindScene(archivedShot, sceneId).GetProperty("shots").EnumerateArray()
                .Single(item => item.GetProperty("id").GetString() == shotId);
            Assert.That(archivedShotData.GetProperty("status").GetString(), Is.EqualTo("Archived"));

            HttpResponseMessage archiveSceneResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/archive", HttpMethod.Post, version);
            Assert.That(archiveSceneResponse.IsSuccessStatusCode, Is.True);
            JsonDocument archivedScene = JsonDocument.Parse(await archiveSceneResponse.Content.ReadAsStringAsync());
            JsonElement archivedSceneData = FindScene(archivedScene, sceneId);
            Assert.That(archivedSceneData.GetProperty("status").GetString(), Is.EqualTo("Archived"));
            Assert.That(archivedSceneData.GetProperty("shots").EnumerateArray()
                .All(item => item.GetProperty("status").GetString() == "Archived"), Is.True);

            HttpResponseMessage foreignProjectResponse = await client.PostAsJsonAsync("/api/production/projects",
                new { name = "Foreign project", description = "" });
            Assert.That(foreignProjectResponse.IsSuccessStatusCode, Is.True);
            JsonDocument foreignProject = JsonDocument.Parse(await foreignProjectResponse.Content.ReadAsStringAsync());
            string foreignProjectId = foreignProject.RootElement.GetProperty("id").GetString();
            long foreignVersion = foreignProject.RootElement.GetProperty("version").GetInt64();
            HttpResponseMessage foreignSceneShot = await SendVersionedAsync(client,
                $"/api/production/projects/{foreignProjectId}/scenes/{sceneId}/shots", HttpMethod.Post, foreignVersion, new { name = "Must not attach" });
            Assert.That((int)foreignSceneShot.StatusCode, Is.EqualTo(400));
            JsonDocument foreignError = JsonDocument.Parse(await foreignSceneShot.Content.ReadAsStringAsync());
            Assert.That(foreignError.RootElement.GetProperty("code").GetString(), Is.EqualTo("project.scene.not_found"));
        }
        finally
        {
            await app.StopAsync();
        }
    }



    [Test]
    public async Task GenerationHistoryRoutesFilterByStatusAndSearchAndRemainProjectScoped()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ApplicationName = typeof(ProductionWorkspaceEndpoints).Assembly.FullName
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<InMemoryProductionProjectRepository>();
        builder.Services.AddSingleton<IProductionProjectRepository>(services => services.GetRequiredService<InMemoryProductionProjectRepository>());
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services.AddSingleton<ProductionProjectService>();
        builder.Services.AddSingleton<ProductionGenerationService>();
        builder.Services.AddSingleton<ProductionGenerationHistoryService>();

        await using WebApplication app = builder.Build();
        app.MapProductionWorkspaceEndpoints();
        await app.StartAsync();
        try
        {
            string address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>().Addresses.Single();
            using HttpClient client = new() { BaseAddress = new Uri(address) };

            async Task<(string Id, long Version)> CreateProject(string name)
            {
                HttpResponseMessage response = await client.PostAsJsonAsync("/api/production/projects",
                    new { name, description = "" });
                Assert.That((int)response.StatusCode, Is.EqualTo(201));
                JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return (document.RootElement.GetProperty("id").GetString(),
                    document.RootElement.GetProperty("version").GetInt64());
            }

            async Task<string> CreateJob(string projectId, long version, string prompt)
            {
                HttpResponseMessage response = await client.PostAsJsonAsync(
                    $"/api/production/projects/{projectId}/generation-jobs",
                    new { engineKey = "comfyui", prompt, negativePrompt = "", settings = new { width = "1280" }, version });
                Assert.That((int)response.StatusCode, Is.EqualTo(201), await response.Content.ReadAsStringAsync());
                JsonDocument created = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return created.RootElement.GetProperty("id").GetString();
            }

            (string firstId, long firstVersion) = await CreateProject("History owner");
            await CreateJob(firstId, firstVersion, "private sunrise prompt");
            string failedJobId = await CreateJob(firstId, firstVersion + 1, "render with backend timeout");
            long currentVersion = firstVersion + 2;
            HttpResponseMessage dispatch = await SendVersionedAsync(client,
                $"/api/production/projects/{firstId}/generation-jobs/{failedJobId}/dispatch",
                HttpMethod.Post, currentVersion, new { dispatchReference = "http-task-42" });
            Assert.That(dispatch.IsSuccessStatusCode, Is.True, await dispatch.Content.ReadAsStringAsync());
            currentVersion++;
            HttpResponseMessage start = await SendVersionedAsync(client,
                $"/api/production/projects/{firstId}/generation-jobs/{failedJobId}/start",
                HttpMethod.Post, currentVersion);
            Assert.That(start.IsSuccessStatusCode, Is.True, await start.Content.ReadAsStringAsync());
            currentVersion++;
            HttpResponseMessage progress = await SendVersionedAsync(client,
                $"/api/production/projects/{firstId}/generation-jobs/{failedJobId}/progress",
                HttpMethod.Post, currentVersion, new { progress = 42 });
            Assert.That(progress.IsSuccessStatusCode, Is.True, await progress.Content.ReadAsStringAsync());
            currentVersion++;
            HttpResponseMessage fail = await SendVersionedAsync(client,
                $"/api/production/projects/{firstId}/generation-jobs/{failedJobId}/fail",
                HttpMethod.Post, currentVersion, new { errorCode = "backend.timeout", errorMessage = "Backend timeout" });
            Assert.That(fail.IsSuccessStatusCode, Is.True, await fail.Content.ReadAsStringAsync());

            HttpResponseMessage detailResponse = await client.GetAsync($"/api/production/projects/{firstId}");
            Assert.That(detailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            JsonDocument detail = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
            Assert.That(detail.RootElement.GetProperty("generationJobs").GetArrayLength(), Is.Zero,
                "Project detail must not serialize an unbounded generation-history collection.");
            Assert.That(detail.RootElement.GetProperty("project").GetProperty("generationCount").GetInt32(), Is.EqualTo(2));

            HttpResponseMessage firstPageResponse = await client.GetAsync(
                $"/api/production/projects/{firstId}/generation-jobs?offset=0&limit=1");
            JsonDocument boundedFirstPage = JsonDocument.Parse(await firstPageResponse.Content.ReadAsStringAsync());
            Assert.That(boundedFirstPage.RootElement.GetProperty("total").GetInt32(), Is.EqualTo(2));
            Assert.That(boundedFirstPage.RootElement.GetProperty("limit").GetInt32(), Is.EqualTo(1));
            Assert.That(boundedFirstPage.RootElement.GetProperty("jobs").GetArrayLength(), Is.EqualTo(1));
            HttpResponseMessage secondPageResponse = await client.GetAsync(
                $"/api/production/projects/{firstId}/generation-jobs?offset=1&limit=1");
            JsonDocument boundedSecondPage = JsonDocument.Parse(await secondPageResponse.Content.ReadAsStringAsync());
            Assert.That(boundedSecondPage.RootElement.GetProperty("offset").GetInt32(), Is.EqualTo(1));
            Assert.That(boundedSecondPage.RootElement.GetProperty("jobs").GetArrayLength(), Is.EqualTo(1));

            (string secondId, long secondVersion) = await CreateProject("Other owner");
            await CreateJob(secondId, secondVersion, "independent night prompt");

            HttpResponseMessage firstHistory = await client.GetAsync(
                $"/api/production/projects/{firstId}/generation-jobs?search=SUNRISE&status=Queued&offset=0&limit=5");
            Assert.That(firstHistory.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            JsonDocument firstPage = JsonDocument.Parse(await firstHistory.Content.ReadAsStringAsync());
            Assert.That(firstPage.RootElement.GetProperty("total").GetInt32(), Is.EqualTo(1));
            Assert.That(firstPage.RootElement.GetProperty("jobs")[0].GetProperty("prompt").GetString(),
                Is.EqualTo("private sunrise prompt"));

            HttpResponseMessage failedHistory = await client.GetAsync(
                $"/api/production/projects/{firstId}/generation-jobs?search=timeout&status=Failed");
            Assert.That(failedHistory.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            JsonDocument failedPage = JsonDocument.Parse(await failedHistory.Content.ReadAsStringAsync());
            Assert.That(failedPage.RootElement.GetProperty("total").GetInt32(), Is.EqualTo(1));
            Assert.That(failedPage.RootElement.GetProperty("jobs")[0].GetProperty("progress").GetInt32(), Is.EqualTo(42));
            Assert.That(failedPage.RootElement.GetProperty("jobs")[0].GetProperty("dispatchReference").GetString(), Is.EqualTo("http-task-42"));

            HttpResponseMessage crossProjectSearch = await client.GetAsync(
                $"/api/production/projects/{firstId}/generation-jobs?search=independent");
            JsonDocument isolatedPage = JsonDocument.Parse(await crossProjectSearch.Content.ReadAsStringAsync());
            Assert.That(isolatedPage.RootElement.GetProperty("total").GetInt32(), Is.Zero);

            HttpResponseMessage invalidStatus = await client.GetAsync(
                $"/api/production/projects/{firstId}/generation-jobs?status=not-a-status");
            Assert.That(invalidStatus.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            JsonDocument invalidStatusBody = JsonDocument.Parse(await invalidStatus.Content.ReadAsStringAsync());
            Assert.That(invalidStatusBody.RootElement.GetProperty("code").GetString(),
                Is.EqualTo("generation.status.invalid"));

            HttpResponseMessage invalidOffset = await client.GetAsync(
                $"/api/production/projects/{firstId}/generation-jobs?offset=-1");
            Assert.That(invalidOffset.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            JsonDocument invalidOffsetBody = JsonDocument.Parse(await invalidOffset.Content.ReadAsStringAsync());
            Assert.That(invalidOffsetBody.RootElement.GetProperty("code").GetString(),
                Is.EqualTo("generation.page.invalid"));

            HttpResponseMessage staleUpdate = await client.PutAsJsonAsync(
                $"/api/production/projects/{firstId}",
                new { name = "Stale replacement", description = (string)null, version = firstVersion });
            Assert.That(staleUpdate.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            JsonDocument conflict = JsonDocument.Parse(await staleUpdate.Content.ReadAsStringAsync());
            Assert.That(conflict.RootElement.GetProperty("code").GetString(),
                Is.EqualTo("project.concurrency_conflict"));
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Test]
    public async Task AssetLibraryListsDuplicatesAndDeletesOnlyUnreferencedMedia()
    {
        string dataDirectory = Path.Combine(Path.GetTempPath(), "pas-production-assets-http-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using WebApplication app = CreateDurableApplication(dataDirectory);
            await app.StartAsync();
            string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
            using HttpClient client = new() { BaseAddress = new Uri(address) };

            HttpResponseMessage create = await client.PostAsJsonAsync("/api/production/projects",
                new { name = "Asset library HTTP", description = "" });
            Assert.That(create.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            JsonDocument created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
            string projectId = created.RootElement.GetProperty("id").GetString();
            long version = created.RootElement.GetProperty("version").GetInt64();
            byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4];

            async Task<string> Upload(string name, long expectedVersion, string sceneId = null, string shotId = null)
            {
                using MultipartFormDataContent form = new();
                ByteArrayContent bytes = new(png);
                form.Add(bytes, "file", name);
                if (sceneId is not null) form.Add(new StringContent(sceneId), "sceneId");
                if (shotId is not null) form.Add(new StringContent(shotId), "shotId");
                if (shotId is not null) form.Add(new StringContent("Reference"), "usage");
                using HttpRequestMessage request = new(HttpMethod.Post, $"/api/production/projects/{projectId}/media");
                request.Headers.TryAddWithoutValidation("If-Match", expectedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
                request.Content = form;
                HttpResponseMessage response = await client.SendAsync(request);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
                JsonDocument result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return result.RootElement.GetProperty("id").GetString();
            }

            string firstAsset = await Upload("first.png", version++);
            string secondAsset = await Upload("second.png", version++);
            HttpResponseMessage inventory = await client.GetAsync($"/api/production/projects/{projectId}/assets");
            Assert.That(inventory.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            JsonDocument assets = JsonDocument.Parse(await inventory.Content.ReadAsStringAsync());
            Assert.That(assets.RootElement.GetArrayLength(), Is.EqualTo(2));
            Assert.That(assets.RootElement[0].GetProperty("contentUrl").GetString(), Does.Contain("/assets/"));

            HttpResponseMessage duplicatesResponse = await client.GetAsync($"/api/production/projects/{projectId}/assets/duplicates");
            JsonDocument duplicates = JsonDocument.Parse(await duplicatesResponse.Content.ReadAsStringAsync());
            Assert.That(duplicates.RootElement.GetArrayLength(), Is.EqualTo(1));
            Assert.That(duplicates.RootElement[0].GetArrayLength(), Is.EqualTo(2));

            using HttpRequestMessage remove = new(HttpMethod.Delete, $"/api/production/projects/{projectId}/assets/{firstAsset}");
            remove.Headers.TryAddWithoutValidation("If-Match", version.ToString(System.Globalization.CultureInfo.InvariantCulture));
            HttpResponseMessage removed = await client.SendAsync(remove);
            Assert.That(removed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await removed.Content.ReadAsStringAsync());

            HttpResponseMessage content = await client.GetAsync($"/api/production/projects/{projectId}/assets/{firstAsset}/content");
            Assert.That(content.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            HttpResponseMessage remaining = await client.GetAsync($"/api/production/projects/{projectId}/assets");
            JsonDocument remainingAssets = JsonDocument.Parse(await remaining.Content.ReadAsStringAsync());
            Assert.That(remainingAssets.RootElement.GetArrayLength(), Is.EqualTo(1));

            using HttpRequestMessage staleRemove = new(HttpMethod.Delete, $"/api/production/projects/{projectId}/assets/{secondAsset}");
            staleRemove.Headers.TryAddWithoutValidation("If-Match", version.ToString(System.Globalization.CultureInfo.InvariantCulture));
            HttpResponseMessage stale = await client.SendAsync(staleRemove);
            Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            HttpResponseMessage createScene = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes", HttpMethod.Post, version + 1, new { name = "Referenced scene" });
            JsonDocument sceneDetails = JsonDocument.Parse(await createScene.Content.ReadAsStringAsync());
            long currentVersion = sceneDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            string sceneId = sceneDetails.RootElement.GetProperty("scenes")[0].GetProperty("id").GetString();
            HttpResponseMessage createShot = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots", HttpMethod.Post, currentVersion, new { name = "Reference shot" });
            JsonDocument shotDetails = JsonDocument.Parse(await createShot.Content.ReadAsStringAsync());
            currentVersion = shotDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            string shotId = shotDetails.RootElement.GetProperty("scenes")[0].GetProperty("shots")[0].GetProperty("id").GetString();
            string attachedAsset = await Upload("attached.png", currentVersion++, sceneId, shotId);

            using HttpRequestMessage blockedRemove = new(HttpMethod.Delete,
                $"/api/production/projects/{projectId}/assets/{attachedAsset}");
            blockedRemove.Headers.TryAddWithoutValidation("If-Match", currentVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            HttpResponseMessage blocked = await client.SendAsync(blockedRemove);
            Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            JsonDocument blockedBody = JsonDocument.Parse(await blocked.Content.ReadAsStringAsync());
            Assert.That(blockedBody.RootElement.GetProperty("code").GetString(), Is.EqualTo("project.asset.in_use"));

            using HttpRequestMessage detach = new(HttpMethod.Delete,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{shotId}/assets/{attachedAsset}?usage=Reference");
            detach.Headers.TryAddWithoutValidation("If-Match", currentVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            HttpResponseMessage detached = await client.SendAsync(detach);
            Assert.That(detached.StatusCode, Is.EqualTo(HttpStatusCode.OK), await detached.Content.ReadAsStringAsync());
            currentVersion++;
            using HttpRequestMessage finalRemove = new(HttpMethod.Delete,
                $"/api/production/projects/{projectId}/assets/{attachedAsset}");
            finalRemove.Headers.TryAddWithoutValidation("If-Match", currentVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            HttpResponseMessage finalRemoved = await client.SendAsync(finalRemove);
            Assert.That(finalRemoved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await finalRemoved.Content.ReadAsStringAsync());
        }
        finally
        {
            if (Directory.Exists(dataDirectory)) Directory.Delete(dataDirectory, recursive: true);
        }
    }

    [Test]
    public async Task ProductionHierarchySurvivesHttpHostRestartWithDurableLiteDb()
    {
        string dataDirectory = Path.Combine(Path.GetTempPath(), "pas-production-http-" + Guid.NewGuid().ToString("N"));
        string projectId = null;
        string sceneId = null;
        string shotId = null;
        string generationJobId = null;
        string otherProjectId = null;
        try
        {
            await using (WebApplication app = CreateDurableApplication(dataDirectory))
            {
                await app.StartAsync();
                string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
                using HttpClient client = new() { BaseAddress = new Uri(address) };

                HttpResponseMessage create = await client.PostAsJsonAsync("/api/production/projects",
                    new { name = "Durable production", description = "Restart verification" });
                JsonDocument project = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
                projectId = project.RootElement.GetProperty("id").GetString();
                long version = project.RootElement.GetProperty("version").GetInt64();

                HttpResponseMessage createScene = await SendVersionedAsync(client,
                    $"/api/production/projects/{projectId}/scenes", HttpMethod.Post, version, new { name = "Persisted scene" });
                JsonDocument sceneDetails = JsonDocument.Parse(await createScene.Content.ReadAsStringAsync());
                version = sceneDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
                sceneId = sceneDetails.RootElement.GetProperty("scenes")[0].GetProperty("id").GetString();

                HttpResponseMessage editScene = await SendVersionedAsync(client,
                    $"/api/production/projects/{projectId}/scenes/{sceneId}", HttpMethod.Put, version,
                    new { name = "Persisted scene", description = "A description stored in LiteDB." });
                JsonDocument editedScene = JsonDocument.Parse(await editScene.Content.ReadAsStringAsync());
                version = editedScene.RootElement.GetProperty("project").GetProperty("version").GetInt64();

                HttpResponseMessage createShot = await SendVersionedAsync(client,
                    $"/api/production/projects/{projectId}/scenes/{sceneId}/shots", HttpMethod.Post, version, new { name = "Persisted shot" });
                JsonDocument shotDetails = JsonDocument.Parse(await createShot.Content.ReadAsStringAsync());
                version = shotDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
                shotId = FindScene(shotDetails, sceneId).GetProperty("shots")[0].GetProperty("id").GetString();

                HttpResponseMessage editShot = await SendVersionedAsync(client,
                    $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{shotId}", HttpMethod.Put, version,
                    new { name = "Persisted hero shot", creativeBrief = "Keep the lead in frame.", prompt = "cinematic close-up", negativePrompt = "blur", durationMilliseconds = 6000, clearDuration = false });
                JsonDocument updatedShot = JsonDocument.Parse(await editShot.Content.ReadAsStringAsync());
                version = updatedShot.RootElement.GetProperty("project").GetProperty("version").GetInt64();

                HttpResponseMessage createJob = await client.PostAsJsonAsync(
                    $"/api/production/projects/{projectId}/generation-jobs",
                    new { engineKey = "comfyui", prompt = "persisted shot prompt", negativePrompt = "blur",
                        settings = new { seed = "42" }, sceneId, shotId, version });
                Assert.That(createJob.IsSuccessStatusCode, Is.True, await createJob.Content.ReadAsStringAsync());
                JsonDocument createdJob = JsonDocument.Parse(await createJob.Content.ReadAsStringAsync());
                generationJobId = createdJob.RootElement.GetProperty("id").GetString();
                version = createdJob.RootElement.GetProperty("projectVersion").GetInt64();

                HttpResponseMessage dispatchJob = await SendVersionedAsync(client,
                    $"/api/production/projects/{projectId}/generation-jobs/{generationJobId}/dispatch",
                    HttpMethod.Post, version, new { dispatchReference = "durable-task-42" });
                Assert.That(dispatchJob.IsSuccessStatusCode, Is.True);
                version++;
                HttpResponseMessage startJob = await SendVersionedAsync(client,
                    $"/api/production/projects/{projectId}/generation-jobs/{generationJobId}/start",
                    HttpMethod.Post, version);
                Assert.That(startJob.IsSuccessStatusCode, Is.True);
                version++;
                HttpResponseMessage progressJob = await SendVersionedAsync(client,
                    $"/api/production/projects/{projectId}/generation-jobs/{generationJobId}/progress",
                    HttpMethod.Post, version, new { progress = 67 });
                Assert.That(progressJob.IsSuccessStatusCode, Is.True);
                version++;
                HttpResponseMessage failJob = await SendVersionedAsync(client,
                    $"/api/production/projects/{projectId}/generation-jobs/{generationJobId}/fail",
                    HttpMethod.Post, version, new { errorCode = "backend.timeout", errorMessage = "Durable backend timeout" });
                Assert.That(failJob.IsSuccessStatusCode, Is.True);
                version++;

                HttpResponseMessage archiveShot = await SendVersionedAsync(client,
                    $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{shotId}/archive", HttpMethod.Post, version);
                Assert.That(archiveShot.IsSuccessStatusCode, Is.True);

                HttpResponseMessage createOther = await client.PostAsJsonAsync("/api/production/projects",
                    new { name = "Independent production", description = "" });
                JsonDocument otherProject = JsonDocument.Parse(await createOther.Content.ReadAsStringAsync());
                otherProjectId = otherProject.RootElement.GetProperty("id").GetString();
            }

            await using (WebApplication restarted = CreateDurableApplication(dataDirectory))
            {
                await restarted.StartAsync();
                string address = restarted.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
                using HttpClient client = new() { BaseAddress = new Uri(address) };
                HttpResponseMessage response = await client.GetAsync($"/api/production/projects/{projectId}");
                Assert.That(response.IsSuccessStatusCode, Is.True);
                JsonDocument restored = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.That(restored.RootElement.GetProperty("project").GetProperty("version").GetInt64(), Is.EqualTo(11));
                JsonElement scene = FindScene(restored, sceneId);
                Assert.That(scene.GetProperty("description").GetString(), Is.EqualTo("A description stored in LiteDB."));
                JsonElement shot = scene.GetProperty("shots").EnumerateArray().Single(item => item.GetProperty("id").GetString() == shotId);
                Assert.That(shot.GetProperty("name").GetString(), Is.EqualTo("Persisted hero shot"));
                Assert.That(shot.GetProperty("creativeBrief").GetString(), Is.EqualTo("Keep the lead in frame."));
                Assert.That(shot.GetProperty("prompt").GetString(), Is.EqualTo("cinematic close-up"));
                Assert.That(shot.GetProperty("durationMilliseconds").GetInt32(), Is.EqualTo(6000));
                Assert.That(shot.GetProperty("status").GetString(), Is.EqualTo("Archived"));
                JsonElement persistedJob = restored.RootElement.GetProperty("generationJobs").EnumerateArray()
                    .Single(item => item.GetProperty("id").GetString() == generationJobId);
                Assert.That(persistedJob.GetProperty("prompt").GetString(), Is.EqualTo("persisted shot prompt"));
                Assert.That(persistedJob.GetProperty("sceneId").GetString(), Is.EqualTo(sceneId));
                Assert.That(persistedJob.GetProperty("shotId").GetString(), Is.EqualTo(shotId));
                Assert.That(persistedJob.GetProperty("settings").GetProperty("seed").GetString(), Is.EqualTo("42"));
                Assert.That(persistedJob.GetProperty("status").GetString(), Is.EqualTo("Failed"));
                Assert.That(persistedJob.GetProperty("progress").GetInt32(), Is.EqualTo(67));
                Assert.That(persistedJob.GetProperty("dispatchReference").GetString(), Is.EqualTo("durable-task-42"));
                Assert.That(persistedJob.GetProperty("errorCode").GetString(), Is.EqualTo("backend.timeout"));

                HttpResponseMessage historyResponse = await client.GetAsync(
                    $"/api/production/projects/{projectId}/generation-jobs?sceneId={sceneId}&shotId={shotId}&status=Failed");
                Assert.That(historyResponse.IsSuccessStatusCode, Is.True);
                JsonDocument history = JsonDocument.Parse(await historyResponse.Content.ReadAsStringAsync());
                Assert.That(history.RootElement.GetProperty("total").GetInt32(), Is.EqualTo(1));

                HttpResponseMessage isolatedResponse = await client.GetAsync($"/api/production/projects/{otherProjectId}");
                JsonDocument isolated = JsonDocument.Parse(await isolatedResponse.Content.ReadAsStringAsync());
                Assert.That(isolated.RootElement.GetProperty("scenes").GetArrayLength(), Is.Zero);
                Assert.That(isolated.RootElement.GetProperty("project").GetProperty("name").GetString(), Is.EqualTo("Independent production"));
            }
        }
        finally
        {
            if (Directory.Exists(dataDirectory)) Directory.Delete(dataDirectory, recursive: true);
        }
    }

    [Test]
    public async Task MediaIntegrityHttpReportIsProjectScopedAndDoesNotExposeStoragePaths()
    {
        string dataDirectory = Path.Combine(Path.GetTempPath(), "pas-production-integrity-http-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using WebApplication app = CreateDurableApplication(dataDirectory);
            await app.StartAsync();
            string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
            using HttpClient client = new() { BaseAddress = new Uri(address) };

            HttpResponseMessage create = await client.PostAsJsonAsync("/api/production/projects",
                new { name = "Integrity report", description = "" });
            JsonDocument created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
            string projectId = created.RootElement.GetProperty("id").GetString();
            long version = created.RootElement.GetProperty("version").GetInt64();
            using MultipartFormDataContent form = new();
            form.Add(new ByteArrayContent(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3 }), "file", "verified.png");
            using HttpRequestMessage upload = new(HttpMethod.Post, $"/api/production/projects/{projectId}/media");
            upload.Headers.TryAddWithoutValidation("If-Match", version.ToString(System.Globalization.CultureInfo.InvariantCulture));
            upload.Content = form;
            HttpResponseMessage uploaded = await client.SendAsync(upload);
            Assert.That(uploaded.StatusCode, Is.EqualTo(HttpStatusCode.Created), await uploaded.Content.ReadAsStringAsync());

            HttpResponseMessage reportResponse = await client.GetAsync($"/api/production/projects/{projectId}/assets/integrity");
            Assert.That(reportResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            string reportJson = await reportResponse.Content.ReadAsStringAsync();
            JsonDocument report = JsonDocument.Parse(reportJson);
            Assert.That(report.RootElement.GetProperty("total").GetInt32(), Is.EqualTo(1));
            Assert.That(report.RootElement.GetProperty("healthy").GetInt32(), Is.EqualTo(1));
            Assert.That(report.RootElement.GetProperty("assets")[0].GetProperty("status").GetString(), Is.EqualTo("Healthy"));
            Assert.That(reportJson, Does.Not.Contain("storageKey"));
            Assert.That(reportJson, Does.Not.Contain("Production/Media"));

            HttpResponseMessage other = await client.PostAsJsonAsync("/api/production/projects",
                new { name = "Isolated project", description = "" });
            JsonDocument otherProject = JsonDocument.Parse(await other.Content.ReadAsStringAsync());
            string otherId = otherProject.RootElement.GetProperty("id").GetString();
            HttpResponseMessage isolatedResponse = await client.GetAsync($"/api/production/projects/{otherId}/assets/integrity");
            JsonDocument isolated = JsonDocument.Parse(await isolatedResponse.Content.ReadAsStringAsync());
            Assert.That(isolated.RootElement.GetProperty("total").GetInt32(), Is.Zero);
            Assert.That(isolated.RootElement.GetProperty("assets").GetArrayLength(), Is.Zero);
        }
        finally
        {
            if (Directory.Exists(dataDirectory)) Directory.Delete(dataDirectory, recursive: true);
        }
    }

    private static WebApplication CreateDurableApplication(string dataDirectory)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ApplicationName = typeof(ProductionWorkspaceEndpoints).Assembly.FullName
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddProductionPersistence(dataDirectory);
        WebApplication app = builder.Build();
        app.MapProductionWorkspaceEndpoints();
        return app;
    }

    private static JsonElement FindScene(JsonDocument document, string sceneId)
        => document.RootElement.GetProperty("scenes").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == sceneId);

    private static async Task<HttpResponseMessage> SendVersionedAsync(HttpClient client, string path, HttpMethod method, long version, object body = null)
    {
        using HttpRequestMessage request = new(method, path);
        request.Headers.TryAddWithoutValidation("If-Match", version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }
}
