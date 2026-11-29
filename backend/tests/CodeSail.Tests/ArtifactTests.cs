using CodeSail.Worker;

namespace CodeSail.Tests;

public sealed class ArtifactTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("codesail-test-");

    [Fact]
    public void MissingIndexCannotBePublished()
    {
        File.WriteAllText(Path.Combine(directory.FullName, "style.css"), "body {}");
        Assert.Throws<InvalidDataException>(() => DistArtifacts.Read(directory.FullName));
    }

    [Fact]
    public void NestedAssetsKeepTheirRelativePathsAndMimeTypes()
    {
        File.WriteAllText(Path.Combine(directory.FullName, "index.html"), "<html></html>");
        DirectoryInfo assets = directory.CreateSubdirectory("assets");
        File.WriteAllText(Path.Combine(assets.FullName, "app.js"), "export {};");

        var result = DistArtifacts.Read(directory.FullName).OrderBy(file => file.Name).ToArray();
        Assert.Collection(result,
            file => Assert.Equal(("assets/app.js", "text/javascript"), (file.Name, file.ContentType)),
            file => Assert.Equal(("index.html", "text/html"), (file.Name, file.ContentType)));
    }

    public void Dispose() => directory.Delete(recursive: true);
}
