// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Platforms.Android;
using PlasmaBuild.Platforms.Apple;
using PlasmaBuild.Platforms.Unix;
using PlasmaBuild.Platforms.Windows;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Tests that change process-wide environment variables (PATH, ANDROID_*, ...) run sequentially.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvironmentVariableCollection
{
    public const string Name = "EnvironmentVariables";
}

/// <summary>
/// SDK detection against fake SDK layouts, fake tools on PATH and environment variables.
/// </summary>
[Collection(EnvironmentVariableCollection.Name)]
public sealed class SdkDetectionTests : IDisposable
{
    private static readonly string[] AndroidVariables = ["ANDROID_NDK_HOME", "ANDROID_NDK_ROOT", "ANDROID_HOME", "ANDROID_SDK_ROOT"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildSdkDetection-{Guid.NewGuid():N}");
    private readonly EnvironmentScope _environment = new();

    public SdkDetectionTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        _environment.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // Android NDK ---------------------------------------------------------------------------------------------------

    [Fact]
    public void AndroidNdk_NdkHome_ReadsTheVersionFromSourceProperties()
    {
        var ndk = CreateNdk("ndk-home", "27.1.12297006");
        ClearAndroidVariables().Set("ANDROID_NDK_HOME", ndk);

        var info = new AndroidNdkSDK().Detect()!;

        info.Version.Should().Be("27.1.12297006");
        info.InstallPath.Should().Be(ndk);
        info.Properties.Should().ContainKey("NdkPath").WhoseValue.Should().Be(ndk);
    }

    [Fact]
    public void AndroidNdk_NdkRoot_IsUsedWhenNdkHomeDoesNotExist()
    {
        var ndk = CreateNdk("ndk-root", "26.3.11579264");
        ClearAndroidVariables()
            .Set("ANDROID_NDK_HOME", Path.Combine(_root, "missing"))
            .Set("ANDROID_NDK_ROOT", ndk);

        var info = new AndroidNdkSDK().Detect()!;

        info.InstallPath.Should().Be(ndk);
        info.Version.Should().Be("26.3.11579264");
    }

    [Fact]
    public void AndroidNdk_AndroidHome_PicksTheNewestSideBySideNdk()
    {
        var sdk = Path.Combine(_root, "sdk");
        Directory.CreateDirectory(Path.Combine(sdk, "ndk", "25.2.9519653"));
        var newest = Path.Combine(sdk, "ndk", "27.1.12297006");
        Directory.CreateDirectory(newest);
        ClearAndroidVariables().Set("ANDROID_HOME", sdk);

        var info = new AndroidNdkSDK().Detect()!;

        info.InstallPath.Should().Be(newest);
        info.Version.Should().Be("27.1.12297006", "the folder name is the version when source.properties is missing");
    }

    [Fact]
    public void AndroidNdk_AndroidSdkRoot_PrefersTheNdkBundle()
    {
        var sdk = Path.Combine(_root, "sdk");
        var bundle = CreateNdk(Path.Combine("sdk", "ndk-bundle"), "21.4.7075529");
        Directory.CreateDirectory(Path.Combine(sdk, "ndk", "27.1.12297006"));
        ClearAndroidVariables().Set("ANDROID_SDK_ROOT", sdk);

        var info = new AndroidNdkSDK().Detect()!;

        info.InstallPath.Should().Be(bundle);
        info.Version.Should().Be("21.4.7075529");
    }

    [NotOnHostFact(HostOs.Windows)]
    public void AndroidNdk_NothingInstalled_ReturnsNull()
    {
        if (Directory.Exists("/opt/android-ndk")) return;
        ClearAndroidVariables().Set("HOME", _root);

        new AndroidNdkSDK().Detect().Should().BeNull();
    }

    [Fact]
    public void AndroidNdk_CreatesAToolchainInsideTheDetectedNdk()
    {
        var ndk = CreateNdk("ndk", "27.1.12297006");
        ClearAndroidVariables().Set("ANDROID_NDK_HOME", ndk);
        var sdk = new AndroidNdkSDK();

        var toolchain = sdk.CreateToolchain(TargetArchitecture.ARM64, sdk.Detect()!);

        toolchain.Should().BeOfType<AndroidNdkToolchain>();
        toolchain.Platform.Should().Be(TargetPlatform.Android);
        toolchain.CompilerPath.Should().StartWith(Path.Combine(ndk, "toolchains", "llvm", "prebuilt"));
    }

    // Linux ---------------------------------------------------------------------------------------------------------

    [OnHostFact(HostOs.Linux)]
    public void Linux_ClangOnPath_IsPreferredWithLlvmArAndLld()
    {
        var bin = CreateDirectory("bin");
        var clang = WriteTool(bin, "clang++-18", "echo 'Ubuntu clang version 18.1.3 (1ubuntu1)'");
        WriteTool(bin, "g++", "echo 'g++ (Ubuntu 13.2.0) 13.2.0'");
        var llvmAr = WriteTool(bin, "llvm-ar", "exit 0");
        WriteTool(bin, "ar", "exit 0");
        var lld = WriteTool(bin, "ld.lld-18", "exit 0");
        _environment.Set("PATH", bin);

        var info = new LinuxSDK().Detect()!;

        info.Version.Should().Be("18.1.3");
        info.InstallPath.Should().Be(bin);
        info.AdditionalPaths["ClangPath"].Should().Be(clang);
        info.AdditionalPaths["ArPath"].Should().Be(llvmAr);
        info.AdditionalPaths["LldPath"].Should().Be(lld);
        new LinuxSDK().CreateToolchain(TargetArchitecture.X64, info).Name.Should().Be("Clang");
    }

    [OnHostFact(HostOs.Linux)]
    public void Linux_WithoutClang_FallsBackToGccAndAr()
    {
        var bin = CreateDirectory("bin");
        var gcc = WriteTool(bin, "g++-13", "echo 'g++-13 (Ubuntu 13.2.0-23ubuntu4) 13.2.0'");
        WriteTool(bin, "llvm-ar", "exit 0");
        var ar = WriteTool(bin, "ar", "exit 0");
        _environment.Set("PATH", bin);

        var info = new LinuxSDK().Detect()!;

        info.AdditionalPaths["ClangPath"].Should().Be(gcc);
        info.AdditionalPaths["ArPath"].Should().Be(ar, "llvm-ar is only used with Clang");
        info.AdditionalPaths.Should().NotContainKey("LldPath");
        new LinuxSDK().CreateToolchain(TargetArchitecture.X64, info).Name.Should().Be("GCC");
    }

    [OnHostFact(HostOs.Linux)]
    public void Linux_NoCompilerOnPath_ReturnsNull()
    {
        _environment.Set("PATH", CreateDirectory("empty"));

        new LinuxSDK().Detect().Should().BeNull();
    }

    [NotOnHostFact(HostOs.Linux)]
    public void Linux_OtherHosts_AreUnavailable()
    {
        var sdk = new LinuxSDK();

        sdk.IsAvailable.Should().BeFalse();
        sdk.Detect().Should().BeNull();
    }

    // FreeBSD -------------------------------------------------------------------------------------------------------

    [NotOnHostFact(HostOs.FreeBSD)]
    public void FreeBsd_OtherHosts_AreUnavailable()
    {
        var sdk = new FreeBsdSDK();

        sdk.IsAvailable.Should().BeFalse();
        sdk.Detect().Should().BeNull();
    }

    [Fact]
    public void FreeBsd_CreatesAClangToolchainThatCrossCompilesForOtherArchitectures()
    {
        var info = new SDKInfo
        {
            Version = "19.1.7",
            InstallPath = "/usr/bin",
            AdditionalPaths = new Dictionary<string, string> { ["ClangPath"] = "/usr/bin/clang++", ["ArPath"] = "/usr/bin/ar" }
        };
        var (architecture, triple) = PlasmaBuild.Platforms.PlatformFactory.GetHostArchitecture() == TargetArchitecture.ARM64
            ? (TargetArchitecture.X64, "x86_64-unknown-freebsd")
            : (TargetArchitecture.ARM64, "aarch64-unknown-freebsd");

        var toolchain = new FreeBsdSDK().CreateToolchain(architecture, info);
        var arguments = toolchain.CommandBuilder.BuildCompileArguments(
            new CompileRequest { SourceFile = "/src/a.cpp", OutputFile = "/obj/a.o", Configuration = BuildConfiguration.Development },
            "/obj/a.o.d");

        toolchain.Platform.Should().Be(TargetPlatform.FreeBSD);
        toolchain.Name.Should().Be("Clang");
        toolchain.CompilerPath.Should().Be("/usr/bin/clang++");
        toolchain.ArchiverPath.Should().Be("/usr/bin/ar");
        arguments.Should().Contain($"--target={triple}");
    }

    // Windows -------------------------------------------------------------------------------------------------------

    [OnHostFact(HostOs.Windows)]
    public void Windows_DetectedInstallation_HasAConsistentLayout()
    {
        var info = new WindowsSDK().Detect();
        if (info == null) return; // Visual Studio is not installed on this host.

        var tools = info.AdditionalPaths["VCToolsInstallDir"];
        Directory.Exists(tools).Should().BeTrue();
        info.Version.Should().Be(info.AdditionalPaths["VCToolsVersion"]);
        Path.GetFileName(tools).Should().Be(info.Version);
        Directory.Exists(Path.Combine(info.AdditionalPaths["WindowsSdkDir"], "Include", info.AdditionalPaths["WindowsSdkVersion"]))
            .Should().BeTrue();
        File.Exists(Path.Combine(info.InstallPath, "VC", "Auxiliary", "Build", "Microsoft.VCToolsVersion.default.txt")).Should().BeTrue();
    }

    [NotOnHostFact(HostOs.Windows)]
    public void Windows_OtherHosts_AreUnavailable()
    {
        var sdk = new WindowsSDK();

        sdk.IsAvailable.Should().BeFalse();
        sdk.Detect().Should().BeNull();
    }

    [Theory]
    [InlineData(TargetArchitecture.X64, "x64")]
    [InlineData(TargetArchitecture.ARM64, "arm64")]
    public void Windows_ToolchainUsesTheVcToolsForTheArchitecture(TargetArchitecture architecture, string folder)
    {
        var tools = Path.Combine(_root, "VC", "Tools", "MSVC", "14.44.35207");
        var info = new SDKInfo
        {
            Version = "14.44.35207",
            InstallPath = _root,
            AdditionalPaths = new Dictionary<string, string> { ["VCToolsInstallDir"] = tools, ["VCToolsVersion"] = "14.44.35207" }
        };

        var toolchain = new WindowsSDK().CreateToolchain(architecture, info);

        toolchain.Should().BeOfType<MsvcToolchain>();
        Path.GetFileName(Path.GetDirectoryName(toolchain.CompilerPath)).Should().Be(folder);
        toolchain.CompilerPath.Should().StartWith(Path.Combine(tools, "bin")).And.EndWith("cl.exe");
        toolchain.LinkerPath.Should().EndWith("link.exe");
        toolchain.ArchiverPath.Should().EndWith("lib.exe");
    }

    // macOS ---------------------------------------------------------------------------------------------------------

    [OnHostFact(HostOs.MacOS)]
    public void Mac_XcrunResults_DescribeTheSdkAndTools()
    {
        var bin = CreateDirectory("bin");
        var sdkPath = CreateDirectory(Path.Combine("SDKs", "MacOSX15.2.sdk"));
        var clang = WriteTool(bin, "clang++", "exit 0");
        var ar = WriteTool(bin, "ar", "exit 0");
        WriteFakeXcrun(bin, sdkPath, clang, ar);
        _environment.Set("PATH", bin).Set("MACOSX_DEPLOYMENT_TARGET", "14.0");

        var info = new MacSDK().Detect()!;

        info.Version.Should().Be("15.2");
        info.InstallPath.Should().Be(bin);
        info.AdditionalPaths["ClangPath"].Should().Be(clang);
        info.AdditionalPaths["ArPath"].Should().Be(ar);
        info.AdditionalPaths["Sysroot"].Should().Be(sdkPath);
        info.AdditionalPaths["DeploymentTarget"].Should().Be("14.0");
    }

    [OnHostFact(HostOs.MacOS)]
    public void Mac_WithoutDeploymentTarget_UsesTheDefault()
    {
        var bin = CreateDirectory("bin");
        WriteFakeXcrun(bin, CreateDirectory("MacOSX.sdk"), WriteTool(bin, "clang++", "exit 0"), WriteTool(bin, "ar", "exit 0"));
        _environment.Set("PATH", bin).Set("MACOSX_DEPLOYMENT_TARGET", null);

        var info = new MacSDK().Detect()!;

        info.AdditionalPaths["DeploymentTarget"].Should().Be(MacSDK.DefaultDeploymentTarget);
    }

    [OnHostFact(HostOs.MacOS)]
    public void Mac_FailingXcrun_ReturnsNullAndKeepsTheReason()
    {
        var bin = CreateDirectory("bin");
        WriteTool(bin, "xcrun", "echo 'You have not agreed to the Xcode license agreements.' >&2\nexit 69");
        _environment.Set("PATH", bin);

        new MacSDK().Detect().Should().BeNull();
        MacSDK.LastError.Should().Contain("license");
    }

    [OnHostFact(HostOs.MacOS)]
    public void Ios_XcodeSelect_FindsTheDeviceAndSimulatorSdks()
    {
        var bin = CreateDirectory("bin");
        var developer = CreateDirectory(Path.Combine("Xcode.app", "Contents", "Developer"));
        var device = CreateDirectory(Path.Combine(developer, "Platforms", "iPhoneOS.platform", "Developer", "SDKs", "iPhoneOS18.2.sdk"));
        var simulator = CreateDirectory(Path.Combine(developer, "Platforms", "iPhoneSimulator.platform", "Developer", "SDKs", "iPhoneSimulator18.2.sdk"));
        WriteTool(bin, "xcode-select", $"echo '{developer}'");
        WriteTool(bin, "xcodebuild", "echo 'Xcode 16.2'\necho 'Build version 16C5032a'");
        _environment.Set("PATH", bin);

        var info = new AppleSDK().Detect()!;

        info.Version.Should().Be("16.2");
        info.InstallPath.Should().Be(developer);
        info.AdditionalPaths["DeviceSdkPath"].Should().Be(device);
        info.AdditionalPaths["SimulatorSdkPath"].Should().Be(simulator);
        info.AdditionalPaths["ToolchainPath"].Should().Be(Path.Combine(developer, "Toolchains", "XcodeDefault.xctoolchain", "usr", "bin"));
    }

    [NotOnHostFact(HostOs.MacOS)]
    public void Apple_OtherHosts_AreUnavailable()
    {
        new MacSDK().Detect().Should().BeNull();
        new AppleSDK().Detect().Should().BeNull();
        new MacSDK().IsAvailable.Should().BeFalse();
        new AppleSDK().IsAvailable.Should().BeFalse();
    }

    // Helpers -------------------------------------------------------------------------------------------------------

    private EnvironmentScope ClearAndroidVariables()
    {
        foreach (var variable in AndroidVariables)
        {
            _environment.Set(variable, null);
        }

        return _environment;
    }

    private string CreateDirectory(string relativePath)
    {
        var path = Path.IsPathRooted(relativePath) ? relativePath : Path.Combine(_root, relativePath);
        Directory.CreateDirectory(path);
        return path;
    }

    private string CreateNdk(string relativePath, string revision)
    {
        var ndk = CreateDirectory(relativePath);
        File.WriteAllText(Path.Combine(ndk, "source.properties"), $"Pkg.Desc = Android NDK\nPkg.Revision = {revision}\n");
        return ndk;
    }

    private static void WriteFakeXcrun(string bin, string sdkPath, string clang, string ar)
    {
        WriteTool(bin, "xcrun", string.Join('\n',
            "case \"$*\" in",
            $"  '--sdk macosx --show-sdk-path') echo '{sdkPath}' ;;",
            $"  '--sdk macosx --find clang++') echo '{clang}' ;;",
            $"  '--sdk macosx --find ar') echo '{ar}' ;;",
            "  '--sdk macosx --show-sdk-version') echo '15.2' ;;",
            "  *) echo \"unexpected arguments: $*\" >&2; exit 1 ;;",
            "esac"));
    }

    private static string WriteTool(string directory, string name, string script)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, $"#!/bin/sh\n{script}\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }
}

/// <summary>
/// Sets environment variables for the lifetime of a test and restores their original values.
/// </summary>
internal sealed class EnvironmentScope : IDisposable
{
    private readonly Dictionary<string, string?> _original = new(StringComparer.Ordinal);

    public EnvironmentScope Set(string name, string? value)
    {
        _original.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
        return this;
    }

    public void Dispose()
    {
        foreach (var (name, value) in _original)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        _original.Clear();
    }
}

public enum HostOs
{
    Windows,
    Linux,
    MacOS,
    FreeBSD
}

internal static class HostOsChecks
{
    public static bool IsCurrent(HostOs host) => host switch
    {
        HostOs.Windows => OperatingSystem.IsWindows(),
        HostOs.Linux => OperatingSystem.IsLinux(),
        HostOs.MacOS => OperatingSystem.IsMacOS(),
        HostOs.FreeBSD => OperatingSystem.IsFreeBSD(),
        _ => false
    };
}

/// <summary>
/// A fact that runs only on the given host operating system.
/// </summary>
public sealed class OnHostFactAttribute : FactAttribute
{
    public OnHostFactAttribute(HostOs host)
    {
        if (!HostOsChecks.IsCurrent(host))
            Skip = $"Requires a {host} host.";
    }
}

/// <summary>
/// A fact that runs on every host operating system except the given one.
/// </summary>
public sealed class NotOnHostFactAttribute : FactAttribute
{
    public NotOnHostFactAttribute(HostOs host)
    {
        if (HostOsChecks.IsCurrent(host))
            Skip = $"Does not apply to a {host} host.";
    }
}
