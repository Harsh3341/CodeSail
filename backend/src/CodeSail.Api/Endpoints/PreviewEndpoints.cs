using System.Text.RegularExpressions;
using CodeSail.Api.Services;
using CodeSail.Core;
using CodeSail.Core.Repositories;

namespace CodeSail.Api.Endpoints;

public static partial class PreviewEndpoints
{
    public static void MapPreviews(this WebApplication app)
    {
        string suffix = "." + app.Configuration["Preview:BaseDomain"]!.Trim('.');
        app.MapMethods("/{**path}", [HttpMethods.Get, HttpMethods.Head], async (HttpContext context,
            IDeploymentStore store, IPreviewArtifacts artifacts, CancellationToken cancellationToken) =>
        {
            string host = context.Request.Host.Host;
            if (!host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return Results.NotFound();
            }

            string slug = host[..^suffix.Length].ToLowerInvariant();
            string path = (context.Request.Path.Value ?? "").TrimStart('/');
            if (!Slug().IsMatch(slug) || path.Contains('\\') || path.Length > 1024 ||
                path.Split('/').Any(segment => segment is "." or ".."))
            {
                return Results.NotFound();
            }

            Deployment? deployment = await store.FindPublishedAsync(slug, cancellationToken);
            if (deployment is null)
            {
                return Results.NotFound();
            }

            string artifactPath = path.Length == 0 || path.EndsWith('/') ? $"{path}index.html" : path;
            PreviewArtifact? artifact = await artifacts.DownloadAsync(deployment.Id, artifactPath, cancellationToken);

            // Redirect directory indexes first so browsers resolve relative assets from the right path.
            if (artifact is null && path.Length > 0 && !path.EndsWith('/') && !Path.HasExtension(path))
            {
                PreviewArtifact? directoryIndex = await artifacts.DownloadAsync(deployment.Id, $"{path}/index.html", cancellationToken);
                if (directoryIndex is not null)
                {
                    await directoryIndex.Content.DisposeAsync();
                    string localUrl = new PathString($"/{path}/").ToUriComponent() + context.Request.QueryString.ToUriComponent();
                    return Results.LocalRedirect(localUrl);
                }
            }

            if (artifact is null && !Path.HasExtension(path) && artifactPath != "index.html" &&
                context.Request.GetTypedHeaders().Accept?.Any(type => type.MediaType == "text/html") == true)
            {
                artifact = await artifacts.DownloadAsync(deployment.Id, "index.html", cancellationToken);
            }

            if (artifact is null)
            {
                return Results.NotFound();
            }

            context.Response.Headers.CacheControl = "public, max-age=30";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Stream(artifact.Content, artifact.ContentType);
        });
    }

    [GeneratedRegex(@"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Slug();
}
