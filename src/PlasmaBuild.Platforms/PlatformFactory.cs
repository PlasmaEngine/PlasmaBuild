// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms.Android;
using PlasmaBuild.Platforms.Apple;
using PlasmaBuild.Platforms.Unix;
using PlasmaBuild.Platforms.WebAssembly;
using PlasmaBuild.Platforms.Windows;

namespace PlasmaBuild.Platforms;

/// <summary>
/// Factory for creating platform SDKs and toolchains.
/// </summary>
public static class PlatformFactory
{
    private static readonly Lazy<IReadOnlyList<IPlatformSDK>> _builtInSdks = new(DiscoverBuiltInSdks);
    private static readonly ConcurrentDictionary<(TargetPlatform, TargetArchitecture), Lazy<ToolchainInfo?>> _toolchainInfo = new();
    
    /// <summary>
    /// Gets all platform SDKs: built-in SDKs followed by SDKs from loaded platform plugins.
    /// </summary>
    public static IReadOnlyList<IPlatformSDK> AllSDKs => [.. _builtInSdks.Value, .. PlatformRegistry.PluginSDKs];
    
    /// <summary>
    /// Gets the SDK for a specific platform.
    /// </summary>
    public static IPlatformSDK? GetSDK(TargetPlatform platform)
    {
        return AllSDKs.FirstOrDefault(s => s.Platform == platform && s.IsAvailable);
    }
    
    /// <summary>
    /// Creates a toolchain for the specified platform and architecture.
    /// </summary>
    public static IToolchain? CreateToolchain(TargetPlatform platform, TargetArchitecture architecture)
    {
        var sdk = GetSDK(platform);
        if (sdk == null) return null;
        
        var sdkInfo = sdk.Detect();
        if (sdkInfo == null) return null;
        
        return sdk.CreateToolchain(architecture, sdkInfo);
    }

    /// <summary>
    /// Applies the toolchain settings of the target being built, such as
    /// <see cref="TargetRules.AndroidMinSdkVersion"/>, to a toolchain created for its platform.
    /// </summary>
    public static IToolchain ConfigureForTarget(IToolchain toolchain, TargetRules target) => toolchain switch
    {
        AndroidNdkToolchain android when target.AndroidMinSdkVersion is { } apiLevel => android.WithApiLevel(apiLevel),
        _ => toolchain
    };
    
    /// <summary>
    /// Describes the toolchain of a platform and architecture for rules (<see cref="BuildContext.Toolchain"/>), or
    /// returns null when its SDK is not installed or the toolchain cannot be created. Detected once per process.
    /// </summary>
    public static ToolchainInfo? GetToolchainInfo(TargetPlatform platform, TargetArchitecture architecture) =>
        _toolchainInfo.GetOrAdd((platform, architecture), key => new Lazy<ToolchainInfo?>(() => DescribeToolchain(key.Item1, key.Item2))).Value;

    private static ToolchainInfo? DescribeToolchain(TargetPlatform platform, TargetArchitecture architecture)
    {
        try
        {
            var sdk = GetSDK(platform);
            var sdkInfo = sdk?.Detect();
            return sdk == null || sdkInfo == null
                ? null
                : ToolchainInfo.FromToolchain(sdk.CreateToolchain(architecture, sdkInfo), sdkInfo);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets the default architecture for a platform.
    /// </summary>
    public static TargetArchitecture GetDefaultArchitecture(TargetPlatform platform)
    {
        return PlatformRegistry.Get(platform)?.DefaultArchitecture ?? TargetArchitecture.X64;
    }
    
    /// <summary>
    /// Gets the current host platform.
    /// </summary>
    public static TargetPlatform GetHostPlatform()
    {
        if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
            return TargetPlatform.Windows;
        if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux))
            return TargetPlatform.Linux;
        if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.FreeBSD))
            return TargetPlatform.FreeBSD;
        if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.OSX))
            return TargetPlatform.Mac;
        
        return TargetPlatform.Unknown;
    }
    
    /// <summary>
    /// Gets the current host architecture.
    /// </summary>
    public static TargetArchitecture GetHostArchitecture()
    {
        // Match the CLI's native default even when the x64 CLI runs through Rosetta.
        var architecture = OperatingSystem.IsMacOS()
            ? System.Runtime.InteropServices.RuntimeInformation.OSArchitecture
            : System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;
        return architecture switch
        {
            System.Runtime.InteropServices.Architecture.X64 => TargetArchitecture.X64,
            System.Runtime.InteropServices.Architecture.X86 => TargetArchitecture.X86,
            System.Runtime.InteropServices.Architecture.Arm64 => TargetArchitecture.ARM64,
            System.Runtime.InteropServices.Architecture.Arm => TargetArchitecture.ARMv7,
            _ => TargetArchitecture.Unknown
        };
    }
    
    /// <summary>
    /// Lists all available platforms with their SDKs.
    /// </summary>
    public static IEnumerable<(TargetPlatform Platform, IPlatformSDK Sdk, SDKInfo? Info)> GetAvailablePlatforms()
    {
        foreach (var sdk in AllSDKs)
        {
            if (sdk.IsAvailable)
            {
                var info = sdk.Detect();
                yield return (sdk.Platform, sdk, info);
            }
        }
    }
    
    /// <summary>
    /// Packagers for a platform: those built into PlasmaBuild, then those from loaded platform plugins.
    /// </summary>
    public static IReadOnlyList<IPlatformPackager> GetPackagers(TargetPlatform platform) =>
    [
        .. BuiltInPlatformExtensions.Packagers.Where(packager => packager.Platform == platform),
        .. PlatformRegistry.GetPackagers(platform)
    ];

    /// <summary>
    /// Deployer for a platform: the one from the platform's plugin, else the one built into PlasmaBuild, else null.
    /// </summary>
    public static IPlatformDeployer? GetDeployer(TargetPlatform platform) =>
        PlatformRegistry.GetDeployer(platform) ??
        BuiltInPlatformExtensions.Deployers.FirstOrDefault(deployer => deployer.Platform == platform);

    private static IReadOnlyList<IPlatformSDK> DiscoverBuiltInSdks()
    {
        return
        [
            new WindowsSDK(),
            new LinuxSDK(),
            new FreeBsdSDK(),
            new AndroidNdkSDK(),
            new AppleSDK(),
            new MacSDK(),
            new EmscriptenSDK()
        ];
    }
}
