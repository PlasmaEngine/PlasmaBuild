// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Platforms.Unix;

/// <summary>
/// Host C++ toolchain for Linux and FreeBSD, driven by Clang or GCC.
/// </summary>
public sealed class ClangToolchain : ClangToolchainBase
{
    /// <summary>
    /// <see cref="SDKInfo.AdditionalPaths"/> key naming the compiler family, <c>Clang</c> or <c>GCC</c>, as detected
    /// from the compiler's version banner. Without it the family is guessed from the compiler's file name.
    /// </summary>
    public const string CompilerFamilyKey = "CompilerFamily";

    public ClangToolchain(SDKInfo sdkInfo, TargetPlatform platform, TargetArchitecture architecture)
        : base(CreateSettings(sdkInfo, platform, architecture))
    {
    }

    // There is no import library on Unix: dependents link against the shared object itself, so the link line names
    // the library the dependency produced instead of a static archive that never exists.
    public override string GetImportLibraryFileName(string outputName, TargetType targetType) =>
        targetType == TargetType.SharedLibrary ? outputName + SharedLibraryExtension : base.GetImportLibraryFileName(outputName, targetType);

    private static ClangToolchainSettings CreateSettings(SDKInfo sdkInfo, TargetPlatform platform, TargetArchitecture architecture)
    {
        var paths = sdkInfo.AdditionalPaths;
        var compiler = paths.GetValueOrDefault("ClangPath", "clang++");
        var isGcc = paths.TryGetValue(CompilerFamilyKey, out var family)
            ? family == "GCC"
            : !Path.GetFileName(compiler).StartsWith("clang", StringComparison.Ordinal);

        // Clang is a cross compiler, so a triple is passed only when targeting a different architecture
        // than the host. GCC targets the host only.
        var triple = !isGcc && architecture != PlatformFactory.GetHostArchitecture()
            ? GetTargetTriple(platform, architecture)
            : null;

        return new ClangToolchainSettings
        {
            Platform = platform,
            Architecture = architecture,
            Name = isGcc ? "GCC" : "Clang",
            Version = sdkInfo.Version,
            CompilerPath = compiler,
            // The compiler driver links, so it picks the right runtime libraries and startup files.
            LinkerPath = compiler,
            ArchiverPath = paths.GetValueOrDefault("ArPath", "ar"),
            SysrootPath = paths.GetValueOrDefault("Sysroot"),
            CommandBuilder = new UnixCommandBuilder
            {
                IsGcc = isGcc,
                UseLld = !isGcc && paths.ContainsKey("LldPath"),
                TargetTriple = triple,
                Sysroot = paths.GetValueOrDefault("Sysroot"),
                PositionIndependentCode = true,
                WriteSoname = true
            }
        };
    }

    private static string GetTargetTriple(TargetPlatform platform, TargetArchitecture architecture)
    {
        var arch = architecture switch
        {
            TargetArchitecture.X64 => "x86_64",
            TargetArchitecture.X86 => "i686",
            TargetArchitecture.ARM64 => "aarch64",
            TargetArchitecture.ARMv7 => "armv7",
            _ => "x86_64"
        };

        return $"{arch}-unknown-{(platform == TargetPlatform.FreeBSD ? "freebsd" : "linux-gnu")}";
    }
}
