using System.Text.Json;
using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.CLI.Tests;

public class PlatformsCommandTests
{
    [Fact]
    public void WriteListJson_DescribesEveryPlatformWithItsSdkState()
    {
        var output = new StringWriter();
        var missing = Path.Combine(Path.GetTempPath(), $"PlasmaBuildMissing-{Guid.NewGuid():N}");

        PlatformsCommand.WriteListJson(
            output,
            PlatformRegistry.Platforms,
            descriptor => descriptor.Platform == TargetPlatform.Windows
                ? new PlatformsCommand.SdkStatus("found", "14.50", @"C:\VS")
                : new PlatformsCommand.SdkStatus("unavailable"),
            [Path.GetTempPath(), missing]);

        using var document = JsonDocument.Parse(output.ToString());
        var platforms = document.RootElement.GetProperty("platforms").EnumerateArray().ToList();
        platforms.Select(platform => platform.GetProperty("name").GetString())
            .Should().Contain(["Windows", "Linux", "Mac", "WebAssembly"]);

        var windows = platforms.Single(platform => platform.GetProperty("name").GetString() == "Windows");
        windows.GetProperty("source").GetString().Should().Be("built-in");
        windows.GetProperty("architectures").EnumerateArray().Select(value => value.GetString()).Should().Contain(["X64", "ARM64"]);
        windows.GetProperty("groups").EnumerateArray().Select(value => value.GetString()).Should().Contain("Desktop");
        windows.GetProperty("sdk").GetProperty("status").GetString().Should().Be("found");
        windows.GetProperty("sdk").GetProperty("version").GetString().Should().Be("14.50");
        windows.GetProperty("isHost").GetBoolean().Should().Be(OperatingSystem.IsWindows());

        var mac = platforms.Single(platform => platform.GetProperty("name").GetString() == "Mac");
        mac.GetProperty("defaultArchitecture").GetString().Should().Be("ARM64");
        mac.GetProperty("sdk").GetProperty("status").GetString().Should().Be("unavailable");

        var webAssembly = platforms.Single(platform => platform.GetProperty("name").GetString() == "WebAssembly");
        webAssembly.GetProperty("architectures").EnumerateArray().Select(value => value.GetString()).Should().Equal("Wasm32");
        webAssembly.GetProperty("defaultArchitecture").GetString().Should().Be("Wasm32");
        webAssembly.GetProperty("groups").EnumerateArray().Select(value => value.GetString()).Should().Contain("WebAssembly");
        webAssembly.GetProperty("isHost").GetBoolean().Should().BeFalse();

        var searchPaths = document.RootElement.GetProperty("pluginSearchPaths").EnumerateArray().ToList();
        searchPaths.Select(path => path.GetProperty("exists").GetBoolean()).Should().Equal(true, false);
    }
}
