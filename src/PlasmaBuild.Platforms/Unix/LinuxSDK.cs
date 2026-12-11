// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Runtime.InteropServices;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Platforms.Unix;

/// <summary>
/// SDK detector for Linux systems. The compiler named by <c>CXX</c> (or the C++ driver matching <c>CC</c>) is used
/// when set; otherwise the newest installed Clang is preferred over GCC.
/// </summary>
public sealed class LinuxSDK : IPlatformSDK
{
    private static readonly string[] DefaultCompilers =
    [
        "clang++-21", "clang++-20", "clang++-19", "clang++-18", "clang++-17", "clang++-16", "clang++-15", "clang++",
        "g++-15", "g++-14", "g++-13", "g++-12", "g++-11", "g++"
    ];

    public TargetPlatform Platform => TargetPlatform.Linux;
    public string Name => "Linux Clang/GCC";

    public bool IsAvailable => RuntimeInformation.IsOSPlatform(OSPlatform.Linux);

    public IReadOnlyList<TargetArchitecture> SupportedArchitectures =>
        [TargetArchitecture.X64, TargetArchitecture.ARM64, TargetArchitecture.ARMv7];

    public SDKInfo? Detect()
    {
        if (!IsAvailable) return null;

        var compiler = HostCompilerSelection.Select(
            Environment.GetEnvironmentVariable, HostTools.Find, HostTools.GetVersionLine, DefaultCompilers);
        if (compiler == null) return null;

        var sdk = HostTools.CreateSdkInfo(compiler);

        // lld is only used when installed; otherwise the compiler's default linker is used.
        if (compiler.IsClang && FindLld() is { } lld)
            sdk.AdditionalPaths["LldPath"] = lld;

        return sdk;
    }

    public IToolchain CreateToolchain(TargetArchitecture architecture, SDKInfo sdkInfo)
    {
        return new ClangToolchain(sdkInfo, TargetPlatform.Linux, architecture);
    }

    private static string? FindLld()
    {
        var lldVersions = new[] { "ld.lld-21", "ld.lld-20", "ld.lld-19", "ld.lld-18", "ld.lld-17", "ld.lld-16", "ld.lld-15", "ld.lld" };
        return lldVersions.Select(HostTools.Find).FirstOrDefault(path => path != null);
    }
}

/// <summary>
/// SDK detector for FreeBSD systems, which ship Clang. <c>CXX</c> and <c>CC</c> select another compiler.
/// </summary>
public sealed class FreeBsdSDK : IPlatformSDK
{
    public TargetPlatform Platform => TargetPlatform.FreeBSD;
    public string Name => "FreeBSD Clang";

    public bool IsAvailable => RuntimeInformation.IsOSPlatform(OSPlatform.FreeBSD);

    public IReadOnlyList<TargetArchitecture> SupportedArchitectures =>
        [TargetArchitecture.X64, TargetArchitecture.ARM64];

    public SDKInfo? Detect()
    {
        if (!IsAvailable) return null;

        var compiler = HostCompilerSelection.Select(
            Environment.GetEnvironmentVariable, HostTools.Find, HostTools.GetVersionLine,
            ["/usr/bin/clang++", "/usr/local/bin/clang++"]);
        return compiler == null ? null : HostTools.CreateSdkInfo(compiler);
    }

    public IToolchain CreateToolchain(TargetArchitecture architecture, SDKInfo sdkInfo)
    {
        return new ClangToolchain(sdkInfo, TargetPlatform.FreeBSD, architecture);
    }
}

/// <summary>
/// Finds and queries host tools for the Linux and FreeBSD SDK detectors.
/// </summary>
internal static class HostTools
{
    /// <summary>
    /// Resolves a program name through PATH, or checks a path containing a slash; null when it does not exist.
    /// </summary>
    public static string? Find(string name)
    {
        if (name.Contains('/'))
            return File.Exists(name) ? Path.GetFullPath(name) : null;

        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/usr/local/bin").Split(':');
        return paths
            .Where(directory => directory.Length > 0)
            .Select(directory => Path.Combine(directory, name))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// The first line a compiler prints for <c>--version</c>, or null when it cannot be run.
    /// </summary>
    public static string? GetVersionLine(string compilerPath)
    {
        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = compilerPath,
                Arguments = "--version",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = System.Diagnostics.Process.Start(startInfo);
            if (process == null) return null;

            var output = process.StandardOutput.ReadLine();
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return output;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    public static SDKInfo CreateSdkInfo(HostCompiler compiler) => new()
    {
        Version = compiler.Version ?? "unknown",
        InstallPath = Path.GetDirectoryName(compiler.CompilerPath) is { Length: > 0 } directory ? directory : "/usr/bin",
        AdditionalPaths = new Dictionary<string, string>
        {
            ["ClangPath"] = compiler.CompilerPath,
            [ClangToolchain.CompilerFamilyKey] = compiler.IsClang ? "Clang" : "GCC",
            ["ArPath"] = compiler.ArchiverPath
        }
    };
}
