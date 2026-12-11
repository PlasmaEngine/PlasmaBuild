namespace PlasmaBuild.CLI.Tests;

/// <summary>
/// Local planning documents and working documents must stay out of the repository.
/// </summary>
public sealed class RepositoryFilesTests
{
    [Theory]
    [InlineData("/plans/")]
    [InlineData("examples/**/*.docx")]
    [InlineData("examples/**/*.pptx")]
    [InlineData("examples/**/*.xlsx")]
    [InlineData("examples/**/~$*")]
    [InlineData("artifacts/")]
    public void GitIgnore_KeepsLocalDocumentsAndBuildOutputsOut(string pattern)
    {
        var root = FindRepositoryRoot();
        if (root == null) return;

        var patterns = File.ReadAllLines(Path.Combine(root, ".gitignore")).Select(line => line.Trim());

        patterns.Should().Contain(pattern);
    }

    [Fact]
    public void Readme_InstallSection_NamesEveryReleasePackage()
    {
        var root = FindRepositoryRoot();
        if (root == null) return;

        var readme = File.ReadAllText(Path.Combine(root, "README.md"));

        readme.Should().Contain("PlasmaBuild-<version>-Windows-x64-Setup.exe")
            .And.Contain("PlasmaBuild-<version>-Windows-x64.zip")
            .And.Contain("PlasmaBuild-<version>-Linux-x64.tar.gz")
            .And.Contain("PlasmaBuild-<version>-macOS-arm64.tar.gz")
            .And.Contain("PlasmaBuild.CLI.<version>.nupkg")
            .And.Contain("PlasmaBuild.Sdk.<version>.nupkg");
    }

    private static string? FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PlasmaBuild.sln")) &&
                File.Exists(Path.Combine(directory.FullName, ".gitignore")))
            {
                return directory.FullName;
            }
        }

        return null;
    }
}
