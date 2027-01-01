using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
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

            HttpResponseMessage shotResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots", HttpMethod.Post, version, new { name = "Establishing shot" });
            Assert.That(shotResponse.IsSuccessStatusCode, Is.True, await shotResponse.Content.ReadAsStringAsync());
            JsonDocument shotDetails = JsonDocument.Parse(await shotResponse.Content.ReadAsStringAsync());
            version = shotDetails.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            string shotId = shotDetails.RootElement.GetProperty("scenes")[0].GetProperty("shots")[0].GetProperty("id").GetString();

            HttpResponseMessage editResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{shotId}", HttpMethod.Put, version,
                new { name = "Hero wide", creativeBrief = "Reveal the location at sunrise.", prompt = "cinematic sunrise", negativePrompt = "text, artifacts", durationMilliseconds = 8500, clearDuration = false });
            Assert.That(editResponse.IsSuccessStatusCode, Is.True, await editResponse.Content.ReadAsStringAsync());
            JsonDocument edited = JsonDocument.Parse(await editResponse.Content.ReadAsStringAsync());
            version = edited.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            JsonElement editedShot = edited.RootElement.GetProperty("scenes")[0].GetProperty("shots")[0];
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
            string secondShotId = secondShotDetails.RootElement.GetProperty("scenes")[0].GetProperty("shots")[1].GetProperty("id").GetString();

            HttpResponseMessage reorderResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{secondShotId}/move", HttpMethod.Post, version, new { order = 0 });
            Assert.That(reorderResponse.IsSuccessStatusCode, Is.True);
            JsonDocument reordered = JsonDocument.Parse(await reorderResponse.Content.ReadAsStringAsync());
            version = reordered.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            Assert.That(reordered.RootElement.GetProperty("scenes")[0].GetProperty("shots")[0].GetProperty("id").GetString(), Is.EqualTo(secondShotId));

            HttpResponseMessage archiveResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/shots/{shotId}/archive", HttpMethod.Post, version);
            Assert.That(archiveResponse.IsSuccessStatusCode, Is.True);
            JsonDocument archivedShot = JsonDocument.Parse(await archiveResponse.Content.ReadAsStringAsync());
            version = archivedShot.RootElement.GetProperty("project").GetProperty("version").GetInt64();
            JsonElement archivedShotData = archivedShot.RootElement.GetProperty("scenes")[0].GetProperty("shots").EnumerateArray()
                .Single(item => item.GetProperty("id").GetString() == shotId);
            Assert.That(archivedShotData.GetProperty("status").GetString(), Is.EqualTo("Archived"));

            HttpResponseMessage archiveSceneResponse = await SendVersionedAsync(client,
                $"/api/production/projects/{projectId}/scenes/{sceneId}/archive", HttpMethod.Post, version);
            Assert.That(archiveSceneResponse.IsSuccessStatusCode, Is.True);
            JsonDocument archivedScene = JsonDocument.Parse(await archiveSceneResponse.Content.ReadAsStringAsync());
            Assert.That(archivedScene.RootElement.GetProperty("scenes")[0].GetProperty("status").GetString(), Is.EqualTo("Archived"));
            Assert.That(archivedScene.RootElement.GetProperty("scenes")[0].GetProperty("shots").EnumerateArray()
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

    private static async Task<HttpResponseMessage> SendVersionedAsync(HttpClient client, string path, HttpMethod method, long version, object body = null)
    {
        using HttpRequestMessage request = new(method, path);
        request.Headers.TryAddWithoutValidation("If-Match", version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }
}
