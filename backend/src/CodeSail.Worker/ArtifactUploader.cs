using System.Net.Http.Headers;

namespace CodeSail.Worker;

internal static class ArtifactUploader
{
    internal static async Task UploadAsync(HttpClient client, Uri container, IReadOnlyList<Artifact> files,
        CancellationToken cancellationToken)
    {
        foreach (Artifact file in files)
        {
            string path = string.Join('/', file.Name.Split('/').Select(Uri.EscapeDataString));
            Uri location = new($"{container.GetLeftPart(UriPartial.Path).TrimEnd('/')}/{path}{container.Query}");
            using HttpRequestMessage request = new(HttpMethod.Put, location);
            request.Headers.Add("x-ms-blob-type", "BlockBlob");
            request.Headers.Add("x-ms-version", "2023-11-03");
            request.Content = new StreamContent(File.OpenRead(file.FullPath));
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(file.ContentType);
            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
        }
    }
}
