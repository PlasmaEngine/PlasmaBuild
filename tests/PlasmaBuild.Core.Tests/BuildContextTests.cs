// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Tests for BuildContext configuration.
/// </summary>
public class BuildContextTests
{
    [Fact]
    public void GetContextId_ReturnsCorrectFormat()
    {
        // Arrange
        var context = CreateTestContext();

        // Act
        var id = context.GetContextId();

        // Assert
        id.Should().Be("Windows-X64-Debug");
    }

    [Theory]
    [InlineData("Windows", TargetArchitecture.X64, BuildConfiguration.Debug, "Windows-X64-Debug")]
    [InlineData("Linux", TargetArchitecture.ARM64, BuildConfiguration.Shipping, "Linux-ARM64-Shipping")]
    [InlineData("Android", TargetArchitecture.ARM64, BuildConfiguration.Development, "Android-ARM64-Development")]
    public void GetContextId_ReturnsCorrectFormat_ForVariousPlatforms(
        string platformName, 
        TargetArchitecture arch, 
        BuildConfiguration config, 
        string expected)
    {
        // Arrange
        var context = new BuildContext
        {
            Platform = TargetPlatform.FromName(platformName),
            Architecture = arch,
            Configuration = config,
            ProjectRoot = "/test",
            OutputDirectory = "/test/bin",
            IntermediateDirectory = "/test/obj"
        };

        // Act
        var id = context.GetContextId();

        // Assert
        id.Should().Be(expected);
    }

    [Fact]
    public void ParallelJobs_DefaultsToProcessorCount()
    {
        // Arrange
        var context = CreateTestContext();

        // Assert
        context.ParallelJobs.Should().Be(Environment.ProcessorCount);
    }

    [Fact]
    public void GlobalDefinitions_InitializesAsEmptyList()
    {
        // Arrange
        var context = CreateTestContext();

        // Assert
        context.GlobalDefinitions.Should().NotBeNull();
        context.GlobalDefinitions.Should().BeEmpty();
    }

    [Fact]
    public void UseUnityBuild_DefaultsToTrue()
    {
        // Arrange
        var context = CreateTestContext();

        // Assert
        context.UseUnityBuild.Should().BeTrue();
    }

    [Fact]
    public void UseDistributedBuild_DefaultsToFalse()
    {
        // Arrange
        var context = CreateTestContext();

        // Assert
        context.UseDistributedBuild.Should().BeFalse();
    }

    private static BuildContext CreateTestContext() => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Debug,
        ProjectRoot = "/test/project",
        OutputDirectory = "/test/project/bin",
        IntermediateDirectory = "/test/project/obj"
    };
}
