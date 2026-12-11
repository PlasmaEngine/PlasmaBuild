// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Platforms;
using PlasmaBuild.Platforms.Android;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// A target's Android minimum API level reaches the NDK toolchain that builds it.
/// </summary>
public class AndroidApiLevelTests
{
    private static readonly SDKInfo Ndk = new() { Version = "27.0", InstallPath = Path.Combine(Path.GetTempPath(), "ndk") };

    [Fact]
    public void AndroidMinSdkVersion_DefaultsToTheToolchainDefault()
    {
        new TestTarget(CreateContext()).AndroidMinSdkVersion.Should().BeNull();
        new AndroidNdkToolchain(Ndk, TargetArchitecture.ARM64).ApiLevel.Should().Be(AndroidNdkToolchain.DefaultApiLevel);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void AndroidMinSdkVersion_RejectsLevelsBelowOne(int level)
    {
        var target = new TestTarget(CreateContext());

        var act = () => target.AndroidMinSdkVersion = level;

        act.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*'Test'*API level*");
    }

    [Fact]
    public void ConfigureForTarget_AppliesTheTargetApiLevel()
    {
        var toolchain = new AndroidNdkToolchain(Ndk, TargetArchitecture.ARM64);
        var target = new TestTarget(CreateContext()) { AndroidMinSdkVersion = 33 };

        var configured = PlatformFactory.ConfigureForTarget(toolchain, target);

        var android = configured.Should().BeOfType<AndroidNdkToolchain>().Subject;
        android.ApiLevel.Should().Be(33);
        android.Architecture.Should().Be(TargetArchitecture.ARM64);
        android.CompilerPath.Should().Be(toolchain.CompilerPath);
        android.CommandBuilder.Should().BeOfType<ClangCommandBuilder>()
            .Which.TargetTriple.Should().Be("aarch64-linux-android33");
        toolchain.ApiLevel.Should().Be(AndroidNdkToolchain.DefaultApiLevel, "the original toolchain is not changed");
    }

    [Theory]
    [InlineData(TargetArchitecture.ARMv7, "armv7a-linux-androideabi26")]
    [InlineData(TargetArchitecture.X64, "x86_64-linux-android26")]
    public void ConfigureForTarget_UsesTheLevelForEveryArchitecture(TargetArchitecture architecture, string triple)
    {
        var target = new TestTarget(CreateContext()) { AndroidMinSdkVersion = 26 };

        var configured = PlatformFactory.ConfigureForTarget(new AndroidNdkToolchain(Ndk, architecture), target);

        ((ClangCommandBuilder)configured.CommandBuilder).TargetTriple.Should().Be(triple);
    }

    [Fact]
    public void ConfigureForTarget_WithoutLevel_KeepsTheToolchain()
    {
        var toolchain = new AndroidNdkToolchain(Ndk, TargetArchitecture.ARM64);

        PlatformFactory.ConfigureForTarget(toolchain, new TestTarget(CreateContext())).Should().BeSameAs(toolchain);
        toolchain.WithApiLevel(AndroidNdkToolchain.DefaultApiLevel).Should().BeSameAs(toolchain);
    }

    [Fact]
    public void ConfigureForTarget_OtherToolchains_AreUnchanged()
    {
        var toolchain = Mock.Of<IToolchain>();
        var target = new TestTarget(CreateContext()) { AndroidMinSdkVersion = 33 };

        PlatformFactory.ConfigureForTarget(toolchain, target).Should().BeSameAs(toolchain);
    }

    [Fact]
    public void Constructor_RejectsLevelsBelowOne()
    {
        var act = () => new AndroidNdkToolchain(Ndk, TargetArchitecture.ARM64, 0);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static BuildContext CreateContext() => new()
    {
        Platform = TargetPlatform.Android,
        Architecture = TargetArchitecture.ARM64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = "/test",
        OutputDirectory = "/test/bin",
        IntermediateDirectory = "/test/obj"
    };

    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
