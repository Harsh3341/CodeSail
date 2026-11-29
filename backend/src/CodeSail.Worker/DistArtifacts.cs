namespace CodeSail.Worker;

public sealed record Artifact(string Name, string FullPath, string ContentType);

public static class DistArtifacts
{
    public static IReadOnlyList<Artifact> Read(string outputDirectory)
    {
        DirectoryInfo root = new(outputDirectory);
        if (!root.Exists || IsLink(root))
        {
            throw new InvalidDataException("The build must produce a real dist directory.");
        }

        List<Artifact> artifacts = [];
        Stack<DirectoryInfo> directories = new();
        directories.Push(root);
        long bytes = 0;
        int entries = 0;
        while (directories.TryPop(out DirectoryInfo? directory))
        {
            foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
            {
                if (IsLink(entry) || entry.Name.Contains('\\'))
                {
                    throw new InvalidDataException("Build output cannot contain links or backslashes in names.");
                }

                if (++entries > 10_000)
                {
                    throw new InvalidDataException("Build output exceeds 10,000 entries.");
                }

                if (entry is DirectoryInfo child)
                {
                    directories.Push(child);
                    continue;
                }

                FileInfo file = (FileInfo)entry;
                bytes += file.Length;
                if (bytes > 256L * 1024 * 1024)
                {
                    throw new InvalidDataException("Build output exceeds 256 MiB.");
                }

                string name = Path.GetRelativePath(root.FullName, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
                artifacts.Add(new(name, file.FullName, GetContentType(file.Extension)));
            }
        }

        if (!artifacts.Exists(file => file.Name == "index.html"))
        {
            throw new InvalidDataException("Build output is missing dist/index.html.");
        }

        return artifacts;
    }

    private static bool IsLink(FileSystemInfo entry) => (entry.Attributes & FileAttributes.ReparsePoint) != 0;

    private static string GetContentType(string extension) => extension.ToLowerInvariant() switch
    {
        ".html" => "text/html",
        ".js" or ".mjs" => "text/javascript",
        ".css" => "text/css",
        ".json" or ".map" => "application/json",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".avif" => "image/avif",
        ".ico" => "image/x-icon",
        ".woff2" => "font/woff2",
        ".woff" => "font/woff",
        ".ttf" => "font/ttf",
        ".wasm" => "application/wasm",
        ".webmanifest" => "application/manifest+json",
        ".txt" => "text/plain",
        ".xml" => "application/xml",
        _ => "application/octet-stream"
    };
}
