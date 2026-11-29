namespace CodeSail.Api.Configuration;

public sealed class AzureOptions
{
    public string StorageEndpoint { get; init; } = "";
    public string ManagedIdentityClientId { get; init; } = "";
    public string JobResourceId { get; init; } = "";
    public string WorkerImage { get; init; } = "";
    public string WorkspaceId { get; init; } = "";
}
