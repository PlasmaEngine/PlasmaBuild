using FluentAssertions;
using Xunit;

namespace PlasmaBuild.VisualStudio.Tests;

public sealed class LauncherSelectionRulesTests
{
    [Theory]
    [InlineData("PlasmaEditor-Development", "Windows-x64", "PlasmaEditor", "Windows-x64")]
    [InlineData("PlasmaEditor-Development", "Windows-ARM64", "PlasmaEditor", "Windows-ARM64")]
    [InlineData("Player-Debug", "Android-ARM64", "Player", "Android-ARM64")]
    public void Matches_SelectsTargetAndPlatform(
        string configuration,
        string activePlatform,
        string target,
        string launcherPlatform)
    {
        LauncherSelectionRules.Matches(configuration, activePlatform, target, launcherPlatform)
            .Should().BeTrue();
    }

    [Theory]
    [InlineData("Player-Development", "Windows-x64", "PlasmaEditor", "Windows-x64")]
    [InlineData("PlasmaEditor-Development", "Windows-ARM64", "PlasmaEditor", "Windows-x64")]
    [InlineData("PlasmaEditorTools-Development", "Windows-x64", "PlasmaEditor", "Windows-x64")]
    public void Matches_RejectsWrongTargetOrPlatform(
        string configuration,
        string activePlatform,
        string target,
        string launcherPlatform)
    {
        LauncherSelectionRules.Matches(configuration, activePlatform, target, launcherPlatform)
            .Should().BeFalse();
    }

    [Theory]
    [InlineData("PlasmaEditor_Windows-x64_Build", "PlasmaEditor", "Windows-x64", "Build")]
    [InlineData("Game_Client_Android-ARM64_Deploy", "Game_Client", "Android-ARM64", "Deploy")]
    public void TryParseLegacyProjectName_ParsesKnownLaunchers(
        string name,
        string target,
        string platform,
        string role)
    {
        LauncherSelectionRules.TryParseLegacyProjectName(name, out var actualTarget, out var actualPlatform, out var actualRole)
            .Should().BeTrue();
        actualTarget.Should().Be(target);
        actualPlatform.Should().Be(platform);
        actualRole.Should().Be(role);
    }

    [Fact]
    public void TryParseLegacyProjectName_RejectsUnrelatedProject()
    {
        LauncherSelectionRules.TryParseLegacyProjectName("RendererFoundation", out _, out _, out _)
            .Should().BeFalse();
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("1.3", 1)]
    [InlineData("2.0", 2)]
    [InlineData("invalid", int.MaxValue)]
    public void ParseIntegrationMajor_ValidatesCompatibilityVersion(string version, int expected)
    {
        LauncherSelectionRules.ParseIntegrationMajor(version).Should().Be(expected);
    }
}
