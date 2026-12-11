// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Runtime.InteropServices;
using PlasmaBuild.Core.Configuration;
using OSArchitecture = System.Runtime.InteropServices.Architecture;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Platforms.Windows;

/// <summary>
/// Microsoft Visual C++ (MSVC) toolchain implementation.
/// </summary>
/// <remarks>
/// Platforms built with MSVC (for example consoles from platform plugins) derive from this class and override
/// <see cref="Platform"/>, <see cref="BuildEnvironment"/> and the command builder.
/// </remarks>
public class MsvcToolchain : ToolchainBase
{
    private readonly SDKInfo _sdkInfo;
    private readonly TargetArchitecture _architecture;
    private readonly Lazy<Dictionary<string, string>> _environment;
    
    public override TargetPlatform Platform => TargetPlatform.Windows;
    public override TargetArchitecture Architecture => _architecture;
    public override string Name => "MSVC";
    public override string Version { get; }
    
    public override string CompilerPath { get; }
    public override string LinkerPath { get; }
    public override string ArchiverPath { get; }
    
    public override string ObjectFileExtension => ".obj";
    public override string StaticLibraryExtension => ".lib";
    public override string SharedLibraryExtension => ".dll";
    public override string ExecutableExtension => ".exe";
    
    public override IReadOnlyDictionary<string, string> Environment => _environment.Value;

    public override IToolCommandBuilder CommandBuilder { get; }

    /// <summary>
    /// The assembler beside <c>cl.exe</c>: <c>ml64.exe</c> for x64, <c>ml.exe</c> for x86 and <c>armasm64.exe</c> for ARM64.
    /// </summary>
    public override IAssembler? Assembler
    {
        get
        {
            var binPath = Path.GetDirectoryName(CompilerPath) ?? "";
            return _architecture switch
            {
                TargetArchitecture.ARM64 => new ArmasmAssembler(Path.Combine(binPath, "armasm64.exe")),
                TargetArchitecture.X86 => new MasmAssembler(Path.Combine(binPath, "ml.exe"), safeExceptionHandlers: true),
                _ => new MasmAssembler(Path.Combine(binPath, "ml64.exe"))
            };
        }
    }

    /// <summary>
    /// rc.exe from the Windows SDK, or null when the SDK has none.
    /// </summary>
    public override string? ResourceCompilerPath { get; }

    /// <summary>
    /// SDK information this toolchain was created from.
    /// </summary>
    protected SDKInfo SdkInfo => _sdkInfo;
    
    public MsvcToolchain(SDKInfo sdkInfo, TargetArchitecture architecture)
        : this(sdkInfo, architecture, new MsvcCommandBuilder { Architecture = architecture })
    {
    }

    protected MsvcToolchain(SDKInfo sdkInfo, TargetArchitecture architecture, MsvcCommandBuilder commandBuilder)
    {
        _sdkInfo = sdkInfo;
        _architecture = architecture;
        CommandBuilder = commandBuilder;
        Version = sdkInfo.Version;
        
        var vcToolsPath = sdkInfo.AdditionalPaths.GetValueOrDefault("VCToolsInstallDir", "");
        var targetArch = architecture switch
        {
            TargetArchitecture.X64 => "x64",
            TargetArchitecture.X86 => "x86",
            TargetArchitecture.ARM64 => "arm64",
            _ => "x64"
        };
        var hostArch = GetHostArchitecture(
            RuntimeInformation.OSArchitecture,
            host => File.Exists(Path.Combine(vcToolsPath, "bin", $"Host{host}", targetArch, "cl.exe")));

        var binPath = Path.Combine(vcToolsPath, "bin", $"Host{hostArch}", targetArch);
        CompilerPath = Path.Combine(binPath, "cl.exe");
        LinkerPath = Path.Combine(binPath, "link.exe");
        ArchiverPath = Path.Combine(binPath, "lib.exe");
        ResourceCompilerPath = FindResourceCompiler(
            sdkInfo.AdditionalPaths.GetValueOrDefault("WindowsSdkDir", ""),
            sdkInfo.AdditionalPaths.GetValueOrDefault("WindowsSdkVersion", ""),
            GetHostArchitecture(RuntimeInformation.OSArchitecture, _ => true),
            File.Exists);

        _environment =new Lazy<Dictionary<string, string>>(() => BuildEnvironment(_sdkInfo, _architecture));
    }
    
    /// <summary>
    /// The architecture of the MSVC tools to run (the <c>Host&lt;arch&gt;</c> folder). ARM64 Windows runs the
    /// native ARM64 tools when they are installed for the target, and the x64 tools under emulation otherwise.
    /// </summary>
    /// <param name="osArchitecture">The architecture of the running Windows.</param>
    /// <param name="hostToolsInstalled">Whether the tools for a host architecture are installed for the target.</param>
    public static string GetHostArchitecture(OSArchitecture osArchitecture, Func<string, bool> hostToolsInstalled) =>
        osArchitecture switch
        {
            OSArchitecture.Arm64 when hostToolsInstalled("arm64") => "arm64",
            OSArchitecture.X86 => "x86",
            _ => "x64"
        };

    /// <summary>
    /// The Windows SDK's rc.exe, preferring the one built for <paramref name="hostArchitecture"/>, or null when none
    /// is installed.
    /// </summary>
    /// <param name="windowsSdkDir">Root of the Windows SDK (<c>Windows Kits\10</c>).</param>
    /// <param name="windowsSdkVersion">SDK version folder, such as <c>10.0.22621.0</c>.</param>
    /// <param name="hostArchitecture">Architecture of the running Windows: <c>x64</c>, <c>x86</c> or <c>arm64</c>.</param>
    /// <param name="fileExists">Whether a file exists.</param>
    public static string? FindResourceCompiler(
        string windowsSdkDir, string windowsSdkVersion, string hostArchitecture, Func<string, bool> fileExists)
    {
        if (string.IsNullOrEmpty(windowsSdkDir)) return null;

        return new[] { hostArchitecture, "x64", "x86" }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(architecture => new[]
            {
                Path.Combine(windowsSdkDir, "bin", windowsSdkVersion, architecture, "rc.exe"),
                // SDKs before 10.0.15063 keep their tools outside a version folder.
                Path.Combine(windowsSdkDir, "bin", architecture, "rc.exe")
            })
            .FirstOrDefault(fileExists);
    }

    /// <summary>
    /// Builds the INCLUDE, LIB and other environment variables passed to the tools.
    /// </summary>
    protected virtual Dictionary<string, string> BuildEnvironment(SDKInfo sdkInfo, TargetArchitecture arch)
    {
        var env = new Dictionary<string, string>(sdkInfo.EnvironmentVariables);
        
        var vcToolsPath = sdkInfo.AdditionalPaths.GetValueOrDefault("VCToolsInstallDir", "");
        var windowsSdkDir = sdkInfo.AdditionalPaths.GetValueOrDefault("WindowsSdkDir", "");
        var windowsSdkVersion = sdkInfo.AdditionalPaths.GetValueOrDefault("WindowsSdkVersion", "");
        
        var archStr = arch switch
        {
            TargetArchitecture.X64 => "x64",
            TargetArchitecture.X86 => "x86",
            TargetArchitecture.ARM64 => "arm64",
            _ => "x64"
        };
        
        var includePaths = new List<string>
        {
            Path.Combine(vcToolsPath, "include"),
            Path.Combine(windowsSdkDir, "Include", windowsSdkVersion, "ucrt"),
            Path.Combine(windowsSdkDir, "Include", windowsSdkVersion, "shared"),
            Path.Combine(windowsSdkDir, "Include", windowsSdkVersion, "um"),
            Path.Combine(windowsSdkDir, "Include", windowsSdkVersion, "winrt")
        };
        
        var libPaths = new List<string>
        {
            Path.Combine(vcToolsPath, "lib", archStr),
            Path.Combine(windowsSdkDir, "Lib", windowsSdkVersion, "ucrt", archStr),
            Path.Combine(windowsSdkDir, "Lib", windowsSdkVersion, "um", archStr)
        };
        
        env["INCLUDE"] = string.Join(";", includePaths);
        env["LIB"] = string.Join(";", libPaths);
        
        return env;
    }
}
