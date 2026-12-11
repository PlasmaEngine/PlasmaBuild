// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.RegularExpressions;
using System.Xml.Linq;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Tests;

public sealed class PlatformPluginApiTests
{
    private static readonly Version Host = PlatformPluginApi.Version;

    [Fact]
    public void IsCompatible_SameVersion_IsTrue()
    {
        PlatformPluginApi.IsCompatible(new Version(Host.Major, Host.Minor)).Should().BeTrue();
    }

    [Fact]
    public void IsCompatible_OlderMinorOfSameMajor_IsTrue()
    {
        // Minor versions only add API, so a plugin built against an older minor version still works.
        PlatformPluginApi.IsCompatible(new Version(Host.Major, 0)).Should().BeTrue();
    }

    [Fact]
    public void IsCompatible_NewerMinor_IsFalse()
    {
        // The plugin may call API this host doesn't have.
        PlatformPluginApi.IsCompatible(new Version(Host.Major, Host.Minor + 1)).Should().BeFalse();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void IsCompatible_OtherMajor_IsFalse(int majorOffset)
    {
        var major = Host.Major + majorOffset;
        if (major < 0)
        {
            major = Host.Major + 2;
        }

        PlatformPluginApi.IsCompatible(new Version(major, 0)).Should().BeFalse();
    }

    [Fact]
    public void SdkPackage_DeclaresTheHostPluginApiVersion()
    {
        var props = XDocument.Load(Path.Combine(RepositoryRoot, "src", "PlasmaBuild.Sdk", "build", "PlasmaBuild.Sdk.props"));

        var declared = props.Descendants("PlasmaBuildPluginApiVersion").Single().Value;

        declared.Should().Be(Host.ToString(2),
            "the SDK checks plugin manifests against this value, so it must match PlatformPluginApi.Version");
    }

    [Fact]
    public void SdkPackage_VersionMatchesTheCli()
    {
        // A plugin built against PlasmaBuild.Sdk x.y.z targets PlasmaBuild x.y.z.
        GetPackageVersion(Path.Combine("src", "PlasmaBuild.Sdk", "PlasmaBuild.Sdk.csproj")).Should()
            .Be(GetPackageVersion(Path.Combine("src", "PlasmaBuild.CLI", "PlasmaBuild.CLI.csproj")));
    }

    private static string GetPackageVersion(string relativeProjectPath)
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot, relativeProjectPath));
        var prefix = Regex.Match(text, "<VersionPrefix>([^<]*)</VersionPrefix>").Groups[1].Value;
        var suffix = Regex.Match(text, "<VersionSuffix>([^<]*)</VersionSuffix>").Groups[1].Value;
        return suffix.Length == 0 ? prefix : $"{prefix}-{suffix}";
    }

    private static string RepositoryRoot
    {
        get
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "PlasmaBuild.sln")))
                {
                    return directory.FullName;
                }
            }

            throw new InvalidOperationException("The repository root (PlasmaBuild.sln) was not found.");
        }
    }
}
