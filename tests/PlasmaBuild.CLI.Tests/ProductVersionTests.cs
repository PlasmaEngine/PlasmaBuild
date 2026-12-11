using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.CLI.Tests;

/// <summary>
/// The product version is defined once, in Directory.Build.props.
/// </summary>
public sealed class ProductVersionTests
{
    [Fact]
    public void CliAssembly_InformationalVersion_MatchesDirectoryBuildProps()
    {
        var root = FindRepositoryRoot();
        if (root == null) return;

        var expected = ReadProductVersion(root);

        var informational = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        informational.Split('+')[0].Should().Be(expected);
    }

    [Fact]
    public void PlasmaBuildAssemblies_KeepTheAssemblyVersionOfThePluginApiMajorVersion()
    {
        // Plugins built against an earlier release must still bind to these assemblies.
        var expected = new Version(PlatformPluginApi.Version.Major, 0, 0, 0);

        typeof(PlatformPluginApi).Assembly.GetName().Version.Should().Be(expected);
        typeof(Program).Assembly.GetName().Version.Should().Be(expected);
    }

    [Fact]
    public void ProjectFiles_DoNotDefineTheirOwnVersion()
    {
        var root = FindRepositoryRoot();
        if (root == null) return;

        var overrides = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .SelectMany(project => XDocument.Load(project).Descendants()
                .Where(element => element.Name.LocalName is "Version" or "VersionPrefix" or "VersionSuffix" or "PackageVersion")
                .Where(element => element.Parent?.Name.LocalName == "PropertyGroup")
                .Select(element => $"{Path.GetRelativePath(root, project)}: <{element.Name.LocalName}>"))
            .ToList();

        overrides.Should().BeEmpty("the version is defined once, in Directory.Build.props");
    }

    [Fact]
    public void WindowsInstaller_TakesTheVersionFromTheBuild()
    {
        var root = FindRepositoryRoot();
        if (root == null) return;

        var script = File.ReadAllText(Path.Combine(root, "installer", "windows", "PlasmaBuild.iss"));

        script.Should().NotContain("#define AppVersion \"", "the installer must not carry a version of its own");
    }

    [Fact]
    public void CiWorkflow_PassesTheBuildVersionToEveryInstallerBuild()
    {
        var root = FindRepositoryRoot();
        if (root == null) return;

        var installerBuilds = File.ReadAllLines(Path.Combine(root, ".github", "workflows", "ci.yml"))
            .Where(line => line.Contains("installer/windows/PlasmaBuild.iss", StringComparison.Ordinal))
            .ToList();

        installerBuilds.Should().NotBeEmpty();
        installerBuilds.Should().OnlyContain(line => line.Contains("\"/DAppVersion=$env:PLASMABUILD_VERSION\"", StringComparison.Ordinal),
            "PLASMABUILD_VERSION is read from Directory.Build.props");
    }

    [Fact]
    public void VisualStudioExtension_TakesItsVersionFromVersionPrefix()
    {
        var root = FindRepositoryRoot();
        if (root == null) return;

        var manifest = XDocument.Load(Path.Combine(root, "src", "PlasmaBuild.VisualStudio", "source.extension.vsixmanifest"));
        var identity = manifest.Descendants().Single(element => element.Name.LocalName == "Identity");
        identity.Attribute("Version")!.Value.Should().Be("|%CurrentProject%;GetVsixVersion|");

        var project = XDocument.Load(Path.Combine(root, "src", "PlasmaBuild.VisualStudio", "PlasmaBuild.VisualStudio.csproj"));
        project.Descendants("VsixVersion").Single().Value.Should().Be("$(VersionPrefix).$(VsixRevision)");
        project.Descendants("Target").Should().Contain(target =>
            (string?)target.Attribute("Name") == "GetVsixVersion" && (string?)target.Attribute("Outputs") == "$(VsixVersion)");
    }

    [Fact]
    public void DocumentationSite_StampsTheVersionFromDirectoryBuildProps()
    {
        var root = FindRepositoryRoot();
        if (root == null) return;

        var page = File.ReadAllText(Path.Combine(root, "docs", "index.html"));
        page.Should().MatchRegex(@"<span class=""version"" data-plasmabuild-version>[^<0-9]*</span>",
            "scripts/build-docs-site.sh fills in the version, so the page must not carry one of its own");

        var script = File.ReadAllText(Path.Combine(root, "scripts", "build-docs-site.sh"));
        script.Should().Contain("<VersionPrefix>").And.Contain("<VersionSuffix>").And.Contain("data-plasmabuild-version");
    }

    [Fact]
    public void VersionsWrittenInDocsAndSamples_MatchDirectoryBuildProps()
    {
        var root = FindRepositoryRoot();
        if (root == null) return;

        var expected = ReadProductVersion(root);
        var files = new[] { "README.md", "docs/plugins.md", "docs/index.html", "src/PlasmaBuild.Sdk/README.md" }
            .Select(path => Path.Combine(root, path))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "installer"), "*", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "examples"), "*.csproj", SearchOption.AllDirectories))
            .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"));

        // A prerelease product version such as 0.1.0-preview.31; documentation shows placeholders instead.
        var productVersion = new Regex(@"\b\d+\.\d+\.\d+-(?:preview|alpha|beta|rc)\.\d+\b");
        var mismatches = files
            .SelectMany(path => productVersion.Matches(File.ReadAllText(path))
                .Where(match => match.Value != expected)
                .Select(match => $"{Path.GetRelativePath(root, path)}: {match.Value}"))
            .ToList();

        mismatches.Should().BeEmpty($"the product version is {expected}, from Directory.Build.props");
    }

    private static string ReadProductVersion(string root)
    {
        var properties = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        var prefix = properties.Descendants("VersionPrefix").Single().Value.Trim();
        var suffix = properties.Descendants("VersionSuffix").Single().Value.Trim();
        return suffix.Length == 0 ? prefix : $"{prefix}-{suffix}";
    }

    private static string? FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PlasmaBuild.sln")) &&
                File.Exists(Path.Combine(directory.FullName, "Directory.Build.props")))
            {
                return directory.FullName;
            }
        }

        return null;
    }
}
