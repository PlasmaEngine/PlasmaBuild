// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Platforms;
using PlasmaBuild.Platforms.Apple;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// The built-in platform SDKs and host detection, including the macOS platform.
/// </summary>
public sealed class PlatformFactoryTests
{
    [Fact]
    public void AllSdks_IncludeTheMacSdkForArm64AndX64()
    {
        var mac = PlatformFactory.AllSDKs.OfType<MacSDK>().Should().ContainSingle().Subject;

        mac.Platform.Should().Be(TargetPlatform.Mac);
        mac.SupportedArchitectures.Should().BeEquivalentTo([TargetArchitecture.ARM64, TargetArchitecture.X64]);
        mac.IsAvailable.Should().Be(OperatingSystem.IsMacOS(), "Apple Clang and the macOS SDK only run on macOS");
    }

    [Fact]
    public void AllSdks_KeepTheIosSdkSeparateFromTheMacSdk()
    {
        PlatformFactory.AllSDKs.Should().Contain(sdk => sdk is AppleSDK && sdk.Platform == TargetPlatform.iOS);
        PlatformFactory.AllSDKs.Where(sdk => sdk.Platform == TargetPlatform.Mac).Should().AllBeOfType<MacSDK>();
    }

    [OnHostFact(HostOs.MacOS)]
    public void HostPlatform_OnMacOS_IsMac()
    {
        PlatformFactory.GetHostPlatform().Should().Be(TargetPlatform.Mac);
        PlatformFactory.GetSDK(TargetPlatform.Mac).Should().BeOfType<MacSDK>();
    }

    [NotOnHostFact(HostOs.MacOS)]
    public void GetSdk_MacOnAnotherHost_IsUnavailable()
    {
        PlatformFactory.GetHostPlatform().Should().NotBe(TargetPlatform.Mac);
        PlatformFactory.GetSDK(TargetPlatform.Mac).Should().BeNull();
    }
}
