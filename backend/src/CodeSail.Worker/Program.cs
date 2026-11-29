using CodeSail.Core.Services;
using CodeSail.Worker;

string? repository = Environment.GetEnvironmentVariable("GIT_REPOSITORY_URL");
string? uploadUrl = Environment.GetEnvironmentVariable("ARTIFACT_UPLOAD_URL");
if (repository is null || !GithubRepository.IsValid(repository) ||
    !Uri.TryCreate(uploadUrl, UriKind.Absolute, out Uri? uploadUri) ||
    uploadUri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uploadUri.Query))
{
    Console.Error.WriteLine("The GitHub repository or artifact destination is not configured.");
    return 1;
}

using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(12));
DirectoryInfo workspace = Directory.CreateTempSubdirectory("codesail-");
string source = Path.Combine(workspace.FullName, "source");

try
{
    Console.WriteLine("Cloning the repository.");
    await BuildProcess.RunAsync("git", ["-c", "http.followRedirects=false", "clone", "--depth", "1", "--", repository, source],
        workspace.FullName, workspace.FullName, timeout.Token);

    Console.WriteLine("Installing dependencies and building the site.");
    string install = File.Exists(Path.Combine(source, "package-lock.json")) ? "ci" : "install";
    await BuildProcess.RunAsync("npm", [install, "--no-audit", "--no-fund"], source, workspace.FullName, timeout.Token);
    await BuildProcess.RunAsync("npm", ["run", "build"], source, workspace.FullName, timeout.Token);

    IReadOnlyList<Artifact> files = DistArtifacts.Read(Path.Combine(source, "dist"));
    using HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false });
    await ArtifactUploader.UploadAsync(client, uploadUri, files, timeout.Token);
    Console.WriteLine($"Published {files.Count} files.");
    return 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("The build or upload timed out.");
    return 1;
}
catch (InvalidDataException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Build failed ({exception.GetType().Name}).");
    return 1;
}
finally
{
    try
    {
        workspace.Delete(recursive: true);
    }
    catch (IOException)
    {
        Console.Error.WriteLine("The temporary workspace could not be removed.");
    }
}
