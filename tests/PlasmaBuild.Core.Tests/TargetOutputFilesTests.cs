// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

public class TargetOutputFilesTests
{
    [Theory]
    [InlineData("Windows", TargetType.Executable, ".exe")]
    [InlineData("Windows", TargetType.SharedLibrary, ".dll")]
    [InlineData("Windows", TargetType.StaticLibrary, ".lib")]
    [InlineData("Linux", TargetType.Executable, "")]
    [InlineData("Linux", TargetType.SharedLibrary, ".so")]
    [InlineData("Linux", TargetType.StaticLibrary, ".a")]
    [InlineData("Mac", TargetType.Executable, "")]
    [InlineData("Mac", TargetType.SharedLibrary, ".dylib")]
    [InlineData("Mac", TargetType.StaticLibrary, ".a")]
    [InlineData("Linux", TargetType.HeaderOnly, "")]
    public void GetExtension_UsesTheDescriptorOrThePlatformConvention(string platform, TargetType type, string expected)
    {
        TargetOutputFiles.GetExtension(type, TargetPlatform.FromName(platform)).Should().Be(expected);
    }

    [Fact]
    public void GetFileName_PrefersTheOutputName()
    {
        var context = new BuildContext
        {
            Platform = TargetPlatform.Windows,
            Architecture = TargetArchitecture.X64,
            Configuration = BuildConfiguration.Development,
            ProjectRoot = Path.GetTempPath(),
            IntermediateDirectory = Path.GetTempPath(),
            OutputDirectory = Path.GetTempPath()
        };
        var target = new GameTarget(context) { OutputName = "Game-Win64" };

        TargetOutputFiles.GetFileName(target, TargetPlatform.Windows).Should().Be("Game-Win64.exe");
        TargetOutputFiles.GetFileName(new GameTarget(context), TargetPlatform.Linux).Should().Be("Game");
    }

    private sealed class GameTarget(BuildContext context) : TargetRules(context);
}
