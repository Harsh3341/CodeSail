using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;

namespace CodeSail.Api.Services;

public sealed record PreviewArtifact(Stream Content, string ContentType);

public interface IPreviewArtifacts
{
    Task<PreviewArtifact?> DownloadAsync(string deploymentId, string path, CancellationToken cancellationToken);
}

public sealed class BlobArtifacts(BlobServiceClient client, TimeProvider clock) : IPreviewArtifacts
{
    public async Task<Uri> PrepareUploadAsync(string deploymentId, CancellationToken cancellationToken)
    {
        BlobContainerClient container = GetContainer(deploymentId);
        await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
        DateTimeOffset start = clock.GetUtcNow().AddMinutes(-5);
        DateTimeOffset expiry = start.AddMinutes(35);
        UserDelegationKey key = (await client.GetUserDelegationKeyAsync(start, expiry, cancellationToken)).Value;
        // The job can upload only to its own container; the preview app reads it with a separate identity.
        BlobSasBuilder sas = new(BlobContainerSasPermissions.Create | BlobContainerSasPermissions.Write, expiry)
        {
            BlobContainerName = container.Name,
            Resource = "c",
            Protocol = SasProtocol.Https,
            StartsOn = start
        };
        return new BlobUriBuilder(container.Uri)
        {
            Sas = sas.ToSasQueryParameters(key, client.AccountName)
        }.ToUri();
    }

    public async Task<bool> HasIndexAsync(string deploymentId, CancellationToken cancellationToken) =>
        (await GetContainer(deploymentId).GetBlobClient("index.html").ExistsAsync(cancellationToken)).Value;

    public async Task<PreviewArtifact?> DownloadAsync(string deploymentId, string path, CancellationToken cancellationToken)
    {
        try
        {
            BlobDownloadStreamingResult result = (await GetContainer(deploymentId).GetBlobClient(path)
                .DownloadStreamingAsync(cancellationToken: cancellationToken)).Value;
            return new(result.Content, result.Details.ContentType ?? "application/octet-stream");
        }
        catch (RequestFailedException exception) when (exception.Status == StatusCodes.Status404NotFound)
        {
            return null;
        }
    }

    private BlobContainerClient GetContainer(string deploymentId) =>
        client.GetBlobContainerClient($"deploy-{Guid.Parse(deploymentId):N}");
}
