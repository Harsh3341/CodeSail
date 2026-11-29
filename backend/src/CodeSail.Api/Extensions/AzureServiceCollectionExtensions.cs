using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using CodeSail.Api.BackgroundServices;
using CodeSail.Api.Configuration;
using CodeSail.Api.Services;
using Microsoft.Extensions.Options;

namespace CodeSail.Api.Extensions;

public static class AzureServiceCollectionExtensions
{
    public static void AddAzureServices(this IServiceCollection services, IConfiguration configuration, bool preview)
    {
        services.AddOptions<AzureOptions>().Bind(configuration.GetSection("Azure"))
            .Validate(options => Uri.TryCreate(options.StorageEndpoint, UriKind.Absolute, out Uri? endpoint) &&
                endpoint.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(endpoint.Query) &&
                Guid.TryParse(options.ManagedIdentityClientId, out _), "Configure the Blob endpoint and managed identity.")
            .Validate(options => preview ||
                (options.JobResourceId.StartsWith("/subscriptions/", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(options.WorkerImage) && Guid.TryParse(options.WorkspaceId, out _)),
                "Configure the Container Apps job, worker image and Log Analytics workspace.")
            .ValidateOnStart();
        services.AddSingleton<TokenCredential>(provider => new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(
            provider.GetRequiredService<IOptions<AzureOptions>>().Value.ManagedIdentityClientId)));
        services.AddSingleton(provider => new BlobServiceClient(
            new Uri(provider.GetRequiredService<IOptions<AzureOptions>>().Value.StorageEndpoint),
            provider.GetRequiredService<TokenCredential>()));
        services.AddSingleton<BlobArtifacts>();
        services.AddSingleton<IPreviewArtifacts>(provider => provider.GetRequiredService<BlobArtifacts>());
        if (preview)
        {
            return;
        }

        services.AddHttpClient("Azure", client => client.Timeout = TimeSpan.FromSeconds(45))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton(provider => new ContainerAppsBuilds(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient("Azure"),
            provider.GetRequiredService<TokenCredential>(), provider.GetRequiredService<IOptions<AzureOptions>>()));
        services.AddSingleton<IBuildLogs>(provider => provider.GetRequiredService<ContainerAppsBuilds>());
        services.AddHostedService<DeploymentWorker>();
    }
}
