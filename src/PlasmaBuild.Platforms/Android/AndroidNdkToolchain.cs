// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Runtime.InteropServices;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// Android NDK toolchain implementation.
/// </summary>
public sealed class AndroidNdkToolchain : ToolchainBase
{
    /// <summary>
    /// API level native code is compiled for: the lowest Android version Plasma games install on (Android 10).
    /// </summary>
    public const int DefaultApiLevel = 29;

    // Google Play requires native libraries aligned for 16 KB memory pages. Every library links against the shared
    // C++ runtime (libc++_shared.so, the NDK driver's default), which the APK carries once.
    private static readonly string[] PageSizeLinkerFlags =
    [
        "-Wl,-z,max-page-size=16384",
        "-Wl,-z,common-page-size=16384"
    ];

    private readonly SDKInfo _sdkInfo;
    private readonly TargetArchitecture _architecture;
    private readonly int _apiLevel;
    
    public override TargetPlatform Platform => TargetPlatform.Android;
    public override TargetArchitecture Architecture => _architecture;
    public override string Name => "Android NDK";
    public override string Version { get; }
    
    public override string CompilerPath { get; }
    public override string LinkerPath { get; }
    public override string ArchiverPath { get; }
    public override string? SysrootPath { get; }
    
    public override string ObjectFileExtension => ".o";
    public override string StaticLibraryExtension => ".a";
    public override string SharedLibraryExtension => ".so";
    public override string ExecutableExtension => "";

    /// <summary>
    /// The minimum API level native code is compiled and linked for.
    /// </summary>
    public int ApiLevel => _apiLevel;
    
    public AndroidNdkToolchain(SDKInfo sdkInfo, TargetArchitecture architecture, int apiLevel = DefaultApiLevel)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(apiLevel, 1);
        _sdkInfo = sdkInfo;
        _architecture = architecture;
        _apiLevel = apiLevel;
        Version = sdkInfo.Version;
        
        var ndkPath = sdkInfo.InstallPath;
        var hostTag = GetHostTag();
        var toolchainPath = Path.Combine(ndkPath, "toolchains", "llvm", "prebuilt", hostTag);
        
        CompilerPath = Path.Combine(toolchainPath, "bin", "clang++");
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            CompilerPath += ".cmd";
        
        LinkerPath = CompilerPath;
        ArchiverPath = Path.Combine(toolchainPath, "bin", "llvm-ar");
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            ArchiverPath += ".exe";
        
        SysrootPath = Path.Combine(toolchainPath, "sysroot");

        var commandBuilder = new ClangCommandBuilder
        {
            TargetTriple = GetTargetTriple(),
            Sysroot = SysrootPath,
            PositionIndependentCode = true,
            WriteSoname = true
        };
        // Code that predates __ANDROID__ checks for ANDROID, as the NDK's own build scripts define it.
        commandBuilder.PlatformDefinitions.Add("ANDROID");
        commandBuilder.PlatformDefinitions.Add($"ANDROID_API={_apiLevel}");
        // Each function and variable in its own section lets the linker drop what nothing references.
        commandBuilder.PlatformCompilerFlags.AddRange(["-ffunction-sections", "-fdata-sections"]);
        commandBuilder.PlatformLinkerFlags.AddRange(PageSizeLinkerFlags);
        commandBuilder.PlatformLinkerFlags.Add("-Wl,--gc-sections");
        // Logging and the native activity, window and asset APIs.
        commandBuilder.PlatformLibraries.AddRange(["log", "android"]);
        CommandBuilder = commandBuilder;
    }

    public override IToolCommandBuilder CommandBuilder { get; }

    /// <summary>
    /// This toolchain for another minimum API level.
    /// </summary>
    public AndroidNdkToolchain WithApiLevel(int apiLevel) =>
        apiLevel == _apiLevel ? this : new AndroidNdkToolchain(_sdkInfo, _architecture, apiLevel);
    
    private static string GetHostTag()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return "windows-x86_64";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return "darwin-x86_64";
        return "linux-x86_64";
    }
    
    private string GetTargetTriple()
    {
        return _architecture switch
        {
            TargetArchitecture.ARM64 => $"aarch64-linux-android{_apiLevel}",
            TargetArchitecture.ARMv7 => $"armv7a-linux-androideabi{_apiLevel}",
            TargetArchitecture.X64 => $"x86_64-linux-android{_apiLevel}",
            TargetArchitecture.X86 => $"i686-linux-android{_apiLevel}",
            _ => $"aarch64-linux-android{_apiLevel}"
        };
    }
}
