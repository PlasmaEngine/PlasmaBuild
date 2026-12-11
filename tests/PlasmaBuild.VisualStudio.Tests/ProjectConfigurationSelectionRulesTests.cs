using FluentAssertions;
using Xunit;

namespace PlasmaBuild.VisualStudio.Tests;

public sealed class ProjectConfigurationSelectionRulesTests
{
    [Fact]
    public void Select_MapsSolutionConfigurationToWindowsLauncherConfiguration()
    {
        var declared = new[]
        {
            ("Debug", "x64"),
            ("Development", "x64"),
            ("Shipping", "x64")
        };

        var selected = ProjectConfigurationSelectionRules.Select(
            "PlasmaEditor-Development",
            "Windows-x64",
            "PlasmaEditor-Development",
            "Windows-x64",
            declared);

        selected.Should().Be(("Development", "x64"));
    }

    [Theory]
    [InlineData("ARM64", "ARM64")]
    [InlineData("Android-ARM64", "Android-ARM64")]
    public void Select_MapsAndroidBuildAndDeployPlatforms(string declaredPlatform, string expectedPlatform)
    {
        var declared = new[] { ("Development", declaredPlatform) };

        var selected = ProjectConfigurationSelectionRules.Select(
            "PlasmaEditor-Development",
            "Android-ARM64",
            "PlasmaEditor-Development",
            "Android-ARM64",
            declared);

        selected.Should().Be(("Development", expectedPlatform));
    }
}
