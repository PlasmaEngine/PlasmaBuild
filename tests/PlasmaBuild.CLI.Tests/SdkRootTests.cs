using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI.Tests;

public sealed class SdkRootTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildSdkRootTests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void TryResolve_InstalledVersion_ReadsEnvironmentVariables()
    {
        var platform = CreatePlatform("Console", "1.00", "2.00");
        File.WriteAllText(Path.Combine(platform, "CurrentlyInstalled.txt"), "1.00\nAutoSDK\n");
        File.WriteAllLines(Path.Combine(platform, "OutputEnvVars.txt"),
        [
            @"CONSOLE_SDK_DIR=X:\SDK\Console\1.00",
            @"ADDPATH=X:\Tools\bin",
            "STRIPPATH=Console"
        ]);

        var install = SdkRoot.TryResolve(_root, "Console", pinnedVersion: null)!;

        install.Version.Should().Be("1.00");
        install.Directory.Should().Be(Path.Combine(platform, "1.00"));
        install.EnvironmentVariables.Should().ContainKey("CONSOLE_SDK_DIR").WhoseValue.Should().Be(@"X:\SDK\Console\1.00");
        install.EnvironmentVariables.Should().NotContainKey("STRIPPATH");
        install.AddPaths.Should().Equal(@"X:\Tools\bin");
    }

    [Fact]
    public void TryResolve_PinnedOtherVersion_IgnoresInstalledEnvironment()
    {
        var platform = CreatePlatform("Console", "1.00", "2.00");
        File.WriteAllText(Path.Combine(platform, "CurrentlyInstalled.txt"), "1.00");
        File.WriteAllText(Path.Combine(platform, "OutputEnvVars.txt"), @"CONSOLE_SDK_DIR=X:\SDK\Console\1.00");

        var install = SdkRoot.TryResolve(_root, "Console", pinnedVersion: "2.00")!;

        install.Version.Should().Be("2.00");
        install.EnvironmentVariables.Should().BeEmpty();
    }

    [Fact]
    public void TryResolve_WithoutMarker_PicksNewestVersionNumerically()
    {
        CreatePlatform("Console", "9.00.00.40", "10.00.00.40", "README");

        SdkRoot.TryResolve(_root, "Console", pinnedVersion: null)!.Version.Should().Be("10.00.00.40");
    }

    [Fact]
    public void TryResolve_MissingPlatformOrVersion_ReturnsNull()
    {
        CreatePlatform("Console", "1.00");

        SdkRoot.TryResolve(_root, "Other", pinnedVersion: null).Should().BeNull();
        SdkRoot.TryResolve(_root, "Console", pinnedVersion: "3.00").Should().BeNull();
    }

    private string CreatePlatform(string name, params string[] versions)
    {
        var platform = Path.Combine(_root, SdkRoot.HostFolder, name);
        foreach (var version in versions)
        {
            Directory.CreateDirectory(Path.Combine(platform, version));
        }

        return platform;
    }
}
