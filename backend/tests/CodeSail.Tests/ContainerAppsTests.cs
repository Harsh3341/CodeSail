using System.Net;
using System.Text.Json;
using Azure.Core;
using CodeSail.Api.Configuration;
using CodeSail.Api.Services;
using Microsoft.Extensions.Options;

namespace CodeSail.Tests;

public sealed class ContainerAppsTests
{
    [Fact]
    public async Task StartReturnsTheExecutionNameAndPassesTheDeploymentUploadUrl()
    {
        string? payload = null;
        using HttpClient client = new(new RecordingHandler(async (request, cancellationToken) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("management.azure.com", request.RequestUri!.Host);
            Assert.EndsWith("/jobs/builder/start", request.RequestUri.AbsolutePath);
            payload = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"name\":\"builder-abc123\"}") };
        }));
        ContainerAppsBuilds builds = new(client, new TestCredential(), Options.Create(new AzureOptions
        {
            JobResourceId = "/subscriptions/example/resourceGroups/codesail/providers/Microsoft.App/jobs/builder",
            WorkerImage = "example.azurecr.io/worker:release"
        }));
        const string upload = "https://example.blob.core.windows.net/deploy-test?signature=test";
        string execution = await builds.StartAsync("deployment-id", "https://github.com/example/site", new Uri(upload), CancellationToken.None);

        using JsonDocument document = JsonDocument.Parse(payload!);
        JsonElement environment = document.RootElement.GetProperty("containers")[0].GetProperty("env");
        Assert.Equal("builder-abc123", execution);
        Assert.Collection(environment.EnumerateArray(),
            variable => Assert.Equal("https://github.com/example/site", variable.GetProperty("value").GetString()),
            variable => Assert.Equal(upload, variable.GetProperty("value").GetString()),
            variable => Assert.Equal("deployment-id", variable.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task InterruptedLaunchRecoversOnlyTheMatchingDeployment()
    {
        using HttpClient client = new(new RecordingHandler((request, _) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            Assert.Equal(HttpMethod.Get, request.Method);
            string body = path.EndsWith("/executions", StringComparison.Ordinal) ? """
                {"value":[
                  {"name":"builder-different","properties":{"template":{"containers":[{"name":"builder","env":[{"name":"DEPLOYMENT_ID","value":"another-deployment"}]}]}}},
                  {"name":"builder-match","properties":{}}
                ]}
                """ : """
                {"name":"builder-match","properties":{"template":{"containers":[{"name":"builder","env":[{"name":"DEPLOYMENT_ID","value":"this-deployment"}]}]}}}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }));
        ContainerAppsBuilds builds = new(client, new TestCredential(), Options.Create(new AzureOptions
        {
            JobResourceId = "/subscriptions/example/resourceGroups/codesail/providers/Microsoft.App/jobs/builder"
        }));

        Assert.Equal("builder-match", await builds.FindExecutionAsync("this-deployment", DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.Null(await builds.FindExecutionAsync("unknown-deployment", DateTimeOffset.UtcNow, CancellationToken.None));
    }

    private sealed class TestCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("test-token", DateTimeOffset.UtcNow.AddMinutes(5));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
