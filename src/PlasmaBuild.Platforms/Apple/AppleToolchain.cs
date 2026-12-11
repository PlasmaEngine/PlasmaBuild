// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Runtime.InteropServices;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Platforms.Apple;

/// <summary>
/// iOS/Xcode toolchain implementation.
/// </summary>
public sealed class AppleToolchain : ToolchainBase
{
    private readonly SDKInfo _sdkInfo;
    private readonly TargetArchitecture _architecture;
    private readonly bool _isSimulator;
    
    public override TargetPlatform Platform => TargetPlatform.iOS;
    public override TargetArchitecture Architecture => _architecture;
    public override string Name => _isSimulator ? "iOS Simulator" : "iOS";
    public override string Version { get; }
    
    public override string CompilerPath { get; }
    public override string LinkerPath { get; }
    public override string ArchiverPath { get; }
    public override string? SysrootPath { get; }
    
    public override string ObjectFileExtension => ".o";
    public override string StaticLibraryExtension => ".a";
    public override string SharedLibraryExtension => ".dylib";
    public override string ExecutableExtension => "";
    
    private readonly string _minVersion;
    
    public AppleToolchain(SDKInfo sdkInfo, TargetArchitecture architecture, bool isSimulator = false, string minVersion = "14.0")
    {
        _sdkInfo = sdkInfo;
        _architecture = architecture;
        _isSimulator = isSimulator;
        _minVersion = minVersion;
        Version = sdkInfo.Version;
        
        var toolchainPath = sdkInfo.AdditionalPaths.GetValueOrDefault("ToolchainPath", "/usr/bin");
        CompilerPath = Path.Combine(toolchainPath, "clang++");
        LinkerPath = CompilerPath;
        ArchiverPath = Path.Combine(toolchainPath, "ar");
        
        SysrootPath = isSimulator 
            ? sdkInfo.AdditionalPaths.GetValueOrDefault("SimulatorSdkPath")
            : sdkInfo.AdditionalPaths.GetValueOrDefault("DeviceSdkPath");

        CommandBuilder = new ClangCommandBuilder
        {
            TargetTriple = GetTargetTriple(),
            Sysroot = SysrootPath
        };
    }

    public override IToolCommandBuilder CommandBuilder { get; }
    
    private string GetTargetTriple()
    {
        var arch = _architecture switch
        {
            TargetArchitecture.ARM64 => "arm64",
            TargetArchitecture.X64 => "x86_64",
            _ => "arm64"
        };
        
        var platform = _isSimulator ? "ios-simulator" : "ios";
        return $"{arch}-apple-{platform}{_minVersion}";
    }
}
