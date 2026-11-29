using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Core;
using CodeSail.Api.Configuration;
using CodeSail.Core;
using Microsoft.Extensions.Options;

namespace CodeSail.Api.Services;

public sealed partial class ContainerAppsBuilds(HttpClient client, TokenCredential credential, IOptions<AzureOptions> options)
    : IBuildLogs
{
    private const string ArmHost = "management.azure.com";
    private const string ApiVersion = "api-version=2025-01-01";
    private static readonly TokenRequestContext ArmScope = new(["https://management.azure.com/.default"]);
    private static readonly TokenRequestContext LogsScope = new(["https://api.loganalytics.io/.default"]);
    private readonly AzureOptions settings = options.Value;

    public async Task<string> StartAsync(string deploymentId, string repository, Uri uploadUri, CancellationToken cancellationToken)
    {
        Uri uri = JobUri("start");
        HttpMethod method = HttpMethod.Post;
        JsonContent? payload = JsonContent.Create(new
        {
            containers = new[]
            {
                new
                {
                    name = "builder",
                    image = settings.WorkerImage,
                    resources = new { cpu = 1, memory = "2Gi" },
                    env = new[]
                    {
                        new { name = "GIT_REPOSITORY_URL", value = repository },
                        new { name = "ARTIFACT_UPLOAD_URL", value = uploadUri.AbsoluteUri },
                        new { name = "DEPLOYMENT_ID", value = deploymentId }
                    }
                }
            }
        });

        while (true)
        {
            using HttpResponseMessage response = await SendAsync(method, uri, ArmScope, payload, cancellationToken);
            response.EnsureSuccessStatusCode();
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(body))
            {
                using JsonDocument document = JsonDocument.Parse(body);
                if (document.RootElement.TryGetProperty("name", out JsonElement name) &&
                    name.GetString() is string execution && IsExecutionName(execution))
                {
                    return execution;
                }
            }

            if (response.StatusCode != HttpStatusCode.Accepted && response.StatusCode != HttpStatusCode.NoContent)
            {
                throw new InvalidOperationException("Azure did not return a build execution name.");
            }

            if (response.Headers.Location is Uri location)
            {
                uri = ArmContinuation(uri, location.OriginalString);
            }
            else if (method == HttpMethod.Post)
            {
                throw new InvalidOperationException("Azure did not return a build operation URL.");
            }

            method = HttpMethod.Get;
            payload = null;
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }
    }

    public async Task<string?> FindExecutionAsync(string deploymentId, DateTimeOffset claimedAt, CancellationToken cancellationToken)
    {
        Uri uri = JobUri("executions");
        while (true)
        {
            using HttpResponseMessage response = await SendAsync(HttpMethod.Get, uri, ArmScope, null, cancellationToken);
            response.EnsureSuccessStatusCode();
            JsonElement page = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            foreach (JsonElement execution in page.GetProperty("value").EnumerateArray())
            {
                string? name = execution.GetProperty("name").GetString();
                JsonElement properties = execution.GetProperty("properties");
                if (name is null || !IsExecutionName(name) ||
                    (properties.TryGetProperty("startTime", out JsonElement start) && start.TryGetDateTimeOffset(out DateTimeOffset startedAt) &&
                        startedAt < claimedAt.AddMinutes(-1)))
                {
                    continue;
                }

                if (!properties.TryGetProperty("template", out JsonElement template) || template.ValueKind == JsonValueKind.Null)
                {
                    using HttpResponseMessage detail = await SendAsync(HttpMethod.Get, JobUri($"executions/{name}"), ArmScope, null, cancellationToken);
                    if (detail.StatusCode == HttpStatusCode.NotFound)
                    {
                        continue;
                    }

                    detail.EnsureSuccessStatusCode();
                    JsonElement result = await detail.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
                    result.GetProperty("properties").TryGetProperty("template", out template);
                }

                if (HasDeploymentId(template, deploymentId))
                {
                    return name;
                }
            }

            if (!page.TryGetProperty("nextLink", out JsonElement next) || next.GetString() is not { Length: > 0 } link)
            {
                return null;
            }

            uri = ArmContinuation(uri, link);
        }
    }

    public async Task<DeploymentStatus> GetStatusAsync(string execution, CancellationToken cancellationToken)
    {
        Uri uri = JobUri($"executions/{Uri.EscapeDataString(execution)}");
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, uri, ArmScope, null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return DeploymentStatus.IN_PROGRESS;
        }

        response.EnsureSuccessStatusCode();
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return result.GetProperty("properties").GetProperty("status").GetString() switch
        {
            "Succeeded" => DeploymentStatus.COMPLETED,
            "Failed" or "Stopped" or "Degraded" => DeploymentStatus.FAILED,
            _ => DeploymentStatus.IN_PROGRESS
        };
    }

    public async Task<IReadOnlyList<BuildLog>> ReadAsync(Deployment deployment, CancellationToken cancellationToken)
    {
        if (deployment.ExecutionName is not string execution || !IsExecutionName(execution))
        {
            return [];
        }

        string query = $"""
            union isfuzzy=true ContainerAppConsoleLogs_CL, (datatable(TimeGenerated:datetime, Log_s:string)[])
            | extend Replica = tostring(column_ifexists('ContainerGroupName_s', column_ifexists('ContainerGroupName_g', '')))
            | where Replica == '{execution}' or Replica startswith_cs '{execution}-'
            | top 1000 by TimeGenerated desc
            | project TimeGenerated, Log_s, EventId = tostring(column_ifexists('_ItemId', hash_sha256(strcat(Replica, TimeGenerated, Log_s))))
            | order by TimeGenerated asc
            """;
        Uri uri = new($"https://api.loganalytics.io/v1/workspaces/{settings.WorkspaceId}/query");
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, uri, LogsScope,
            JsonContent.Create(new { query, timespan = "P7D" }), cancellationToken);
        response.EnsureSuccessStatusCode();
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return result.GetProperty("tables")[0].GetProperty("rows").EnumerateArray()
            .Select(row => new BuildLog(row[2].GetString()!, deployment.Id, row[1].GetString()!, row[0].GetDateTimeOffset()))
            .ToArray();
    }

    private Uri JobUri(string operation) => new($"https://{ArmHost}{settings.JobResourceId}/{operation}?{ApiVersion}");

    private bool IsExecutionName(string name) => ExecutionName().IsMatch(name) &&
        name.StartsWith(settings.JobResourceId[(settings.JobResourceId.LastIndexOf('/') + 1)..] + "-", StringComparison.Ordinal);

    private static Uri ArmContinuation(Uri current, string link)
    {
        Uri uri = new(current, link);
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.Host.Equals(ArmHost, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Azure returned an unexpected operation URL.");
        }

        return uri;
    }

    private static bool HasDeploymentId(JsonElement template, string deploymentId)
    {
        if (template.ValueKind != JsonValueKind.Object || !template.TryGetProperty("containers", out JsonElement containers))
        {
            return false;
        }

        return containers.EnumerateArray().Any(container => container.GetProperty("name").GetString() == "builder" &&
            container.TryGetProperty("env", out JsonElement environment) && environment.EnumerateArray().Any(variable =>
                variable.GetProperty("name").GetString() == "DEPLOYMENT_ID" &&
                variable.TryGetProperty("value", out JsonElement value) && value.GetString() == deploymentId));
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri uri, TokenRequestContext scope,
        HttpContent? content, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(method, uri) { Content = content };
        AccessToken token = await credential.GetTokenAsync(scope, cancellationToken);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return await client.SendAsync(request, cancellationToken);
    }

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]{0,95}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ExecutionName();
}
