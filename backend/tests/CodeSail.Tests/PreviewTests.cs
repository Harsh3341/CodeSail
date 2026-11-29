using System.Net;
using System.Text;
using CodeSail.Api.Endpoints;
using CodeSail.Api.Repositories;
using CodeSail.Api.Services;
using CodeSail.Core;
using CodeSail.Core.Repositories;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CodeSail.Tests;

public sealed class PreviewTests
{
    [Fact]
    public async Task ExistingDirectoryRedirectsBeforeSinglePageFallback()
    {
        InMemoryDeploymentStore store = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await store.AddProjectAsync(new Project("project", "Demo", "https://github.com/example/site", "demo", null, now, now),
            CancellationToken.None);
        await store.AddDeploymentAsync(new Deployment("deployment", "project", DeploymentStatus.COMPLETED, now, now, "builder-preview"),
            CancellationToken.None);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["Preview:BaseDomain"] = "sites.example.test";
        builder.Services.AddSingleton<IDeploymentStore>(store);
        builder.Services.AddSingleton<IPreviewArtifacts>(new PublishedFiles());
        await using WebApplication app = builder.Build();
        app.MapPreviews();
        await app.StartAsync();

        using HttpClient client = app.GetTestClient();
        client.BaseAddress = new Uri("http://demo.sites.example.test");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        using HttpResponseMessage response = await client.GetAsync("/docs?lang=en");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/docs/?lang=en", response.Headers.Location?.OriginalString);
        Assert.Equal("docs page", await client.GetStringAsync("/docs/?lang=en"));
        Assert.Equal("root page", await client.GetStringAsync("/spa-route"));
    }

    private sealed class PublishedFiles : IPreviewArtifacts
    {
        public Task<PreviewArtifact?> DownloadAsync(string deploymentId, string path, CancellationToken cancellationToken)
        {
            string? content = path switch
            {
                "index.html" => "root page",
                "docs/index.html" => "docs page",
                _ => null
            };
            return Task.FromResult(content is null ? null : new PreviewArtifact(new MemoryStream(Encoding.UTF8.GetBytes(content)), "text/html"));
        }
    }
}
