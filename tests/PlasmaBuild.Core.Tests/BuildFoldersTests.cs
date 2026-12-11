namespace PlasmaBuild.Core.Tests;

public sealed class BuildFoldersTests
{
    [Theory]
    [InlineData("Windows", TargetArchitecture.X64, "Windows_Development")]
    [InlineData("Windows", TargetArchitecture.ARM64, "Windows_ARM64_Development")]
    [InlineData("Mac", TargetArchitecture.ARM64, "Mac_Development")]
    [InlineData("Mac", TargetArchitecture.X64, "Mac_X64_Development")]
    [InlineData("Linux", TargetArchitecture.Unknown, "Linux_Development")]
    public void GetFolderName_AddsTheArchitectureOnlyWhenItIsNotThePlatformDefault(
        string platformName, TargetArchitecture architecture, string expected)
    {
        TargetPlatform.TryParse(platformName, out var platform).Should().BeTrue();
        BuildFolders.GetFolderName(platform, architecture, BuildConfiguration.Development).Should().Be(expected);
        BuildFolders.GetFolderName(platform, architecture, "Development").Should().Be(expected);
    }
}
