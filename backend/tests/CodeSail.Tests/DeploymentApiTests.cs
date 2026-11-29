using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CodeSail.Tests;

public sealed class DeploymentApiTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task ProjectAndDeploymentPreserveFrontendContracts()
    {
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage created = await client.PostAsJsonAsync("/project", new
        {
            name = "Sample",
            githubUrl = "https://github.com/example/sample"
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement project = (await created.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("project");
        string projectId = project.GetProperty("id").GetString()!;
        Assert.Equal("Sample", project.GetProperty("name").GetString());

        using HttpResponseMessage response = await client.PostAsJsonAsync("/deploy", new { projectId });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement deployment = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("queued", deployment.GetProperty("status").GetString());
        string deploymentId = deployment.GetProperty("data").GetProperty("deploymentId").GetString()!;
        Assert.NotEqual(projectId, deploymentId);
        JsonElement logs = await client.GetFromJsonAsync<JsonElement>($"/logs/{deploymentId}");
        Assert.Empty(logs.GetProperty("logs").EnumerateArray());
    }

    [Theory]
    [InlineData("https://github.com.example.org/owner/repo")]
    [InlineData("https://github.com@127.0.0.1/owner/repo")]
    [InlineData("https://github.com/owner/repo/tree/main")]
    [InlineData("http://github.com/owner/repo")]
    [InlineData("https://github.com/owner/repo?ref=main")]
    public async Task ProjectRejectsUnsupportedGitUrls(string githubUrl)
    {
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/project", new { name = "Demo", githubUrl });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DeployWithUnknownProjectReturnsNotFound()
    {
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/deploy", new { projectId = "missing" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ConfiguredManagementKeyIsRequiredForDeployments()
    {
        const string key = "local-test-management-key-for-codesail";
        using WebApplicationFactory<Program> secured = factory.WithWebHostBuilder(
            builder => builder.UseSetting("Management:ApiKey", key));
        using HttpClient client = secured.CreateClient();
        using HttpResponseMessage unauthorized = await client.PostAsJsonAsync("/deploy", new { projectId = "missing" });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", key);
        using HttpResponseMessage authorized = await client.PostAsJsonAsync("/deploy", new { projectId = "missing" });
        Assert.Equal(HttpStatusCode.NotFound, authorized.StatusCode);
    }
}
