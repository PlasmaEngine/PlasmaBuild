using FluentAssertions;
using Xunit;

namespace PlasmaBuild.VisualStudio.Tests;

public sealed class LaunchMetadataRulesTests
{
    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("", false)]
    [InlineData("yes", false)]
    public void DeploysWithVisualStudio_ReadsTheLauncherProperty(string value, bool expected)
    {
        LaunchMetadataRules.DeploysWithVisualStudio(value).Should().Be(expected);
    }

    [Theory]
    [InlineData("Windows-x64", "Windows")]
    [InlineData("Android-ARM64", "Android")]
    [InlineData("Linux-ARM64", "Linux")]
    [InlineData("x64", "x64")]
    public void GetPlatformName_TakesThePlatformOfTheSolutionPlatform(string solutionPlatform, string expected)
    {
        LaunchMetadataRules.GetPlatformName(solutionPlatform).Should().Be(expected);
    }

    [Theory]
    [InlineData("Windows-x64", "x64")]
    [InlineData("Windows-ARM64", "ARM64")]
    [InlineData("Android-ARM64", "ARM64")]
    [InlineData("x64", "x64")]
    [InlineData("", "x64")]
    public void GetProjectPlatform_TakesTheArchitectureOfTheSolutionPlatform(string solutionPlatform, string expected)
    {
        LaunchMetadataRules.GetProjectPlatform(solutionPlatform).Should().Be(expected);
    }

    [Fact]
    public void FindLegacyDeployProject_FindsTheDeployProjectOfTheSameTargetAndPlatform()
    {
        (string Target, string SolutionPlatform, string? Role)[] projects =
        [
            ("Player", "Android-ARM64", "Build"),
            ("Player", "Windows-x64", "Deploy"),
            ("Viewer", "Android-ARM64", "Deploy"),
            ("Player", "Android-ARM64", "Deploy")
        ];

        LaunchMetadataRules.FindLegacyDeployProject(projects, "Player", "Android-ARM64").Should().Be(3);
    }

    [Fact]
    public void FindLegacyDeployProject_WithoutDeployProject_LaunchesTheBuildOutput()
    {
        (string Target, string SolutionPlatform, string? Role)[] projects =
        [
            ("Editor", "Windows-x64", "Build"),
            ("Editor", "Windows-x64", null)
        ];

        LaunchMetadataRules.FindLegacyDeployProject(projects, "Editor", "Windows-x64").Should().Be(-1);
    }
}
