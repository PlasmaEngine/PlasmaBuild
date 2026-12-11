// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Platforms.Windows;

/// <summary>
/// The LLVM tools that replace cl.exe, link.exe and lib.exe.
/// </summary>
public sealed record LlvmWindowsTools(string ClangCl, string LldLink, string LlvmLib);

/// <summary>
/// Windows toolchain that compiles with clang-cl, links with lld-link and archives with llvm-lib, using the MSVC
/// headers, libraries and resource compiler. Selected by setting <see cref="CompilerVariable"/> to <c>clang-cl</c>
/// (or to the path of a clang-cl.exe).
/// </summary>
public sealed class ClangClToolchain : MsvcToolchain
{
    /// <summary>
    /// Environment variable that selects the Windows compiler: <c>msvc</c> (the default), <c>clang-cl</c>, or the
    /// path of a clang-cl.exe whose folder also holds lld-link.exe and llvm-lib.exe.
    /// </summary>
    public const string CompilerVariable = "PLASMABUILD_WINDOWS_COMPILER";

    public ClangClToolchain(SDKInfo sdkInfo, TargetArchitecture architecture, LlvmWindowsTools tools)
        : base(sdkInfo, architecture, new ClangClCommandBuilder { Architecture = architecture })
    {
        CompilerPath = tools.ClangCl;
        LinkerPath = tools.LldLink;
        ArchiverPath = tools.LlvmLib;
    }

    public override string Name => "clang-cl";
    public override string CompilerPath { get; }
    public override string LinkerPath { get; }
    public override string ArchiverPath { get; }

    /// <summary>
    /// Whether <see cref="CompilerVariable"/>'s value asks for clang-cl.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value names no known compiler.</exception>
    public static bool IsRequested(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().ToLowerInvariant() is "msvc" or "cl" or "cl.exe") return false;
        if (value.Trim().ToLowerInvariant() is "clang-cl" or "clang-cl.exe" ||
            Path.GetFileName(value.Trim()).Equals("clang-cl.exe", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        throw new InvalidOperationException(
            $"{CompilerVariable} is '{value}'; set it to 'msvc', 'clang-cl' or the path of a clang-cl.exe.");
    }

    /// <summary>
    /// Finds clang-cl, lld-link and llvm-lib in one folder: the folder of a requested clang-cl.exe, else the LLVM
    /// that a Visual Studio installation includes (its "C++ Clang tools for Windows" component), a standalone LLVM
    /// in Program Files, or one on PATH.
    /// </summary>
    /// <param name="requested">The value of <see cref="CompilerVariable"/>.</param>
    /// <param name="visualStudioPaths">Visual Studio installation folders, the one whose MSVC is used first.</param>
    /// <param name="programFiles">The Program Files folder.</param>
    /// <param name="hostArchitecture">Architecture of the running Windows: <c>x64</c>, <c>x86</c> or <c>arm64</c>.</param>
    /// <param name="fileExists">Whether a file exists.</param>
    /// <param name="findOnPath">Finds a program on PATH; null when it is not there.</param>
    /// <returns>The tools, or null when no folder holds all three.</returns>
    public static LlvmWindowsTools? FindTools(
        string? requested,
        IEnumerable<string> visualStudioPaths,
        string programFiles,
        string hostArchitecture,
        Func<string, bool> fileExists,
        Func<string, string?> findOnPath)
    {
        IEnumerable<string?> folders = requested != null && (requested.Contains('\\') || requested.Contains('/'))
            ? [Path.GetDirectoryName(requested.Trim())]
            : visualStudioPaths
                .SelectMany(visualStudio => new[]
                {
                    Path.Combine(visualStudio, "VC", "Tools", "Llvm", hostArchitecture == "arm64" ? "ARM64" : "x64", "bin"),
                    Path.Combine(visualStudio, "VC", "Tools", "Llvm", "bin")
                })
                .Append(Path.Combine(programFiles, "LLVM", "bin"))
                .Append(findOnPath("clang-cl.exe") is { } onPath ? Path.GetDirectoryName(onPath) : null);

        return folders
            .Where(folder => !string.IsNullOrEmpty(folder))
            .Select(folder => new LlvmWindowsTools(
                Path.Combine(folder!, "clang-cl.exe"),
                Path.Combine(folder!, "lld-link.exe"),
                Path.Combine(folder!, "llvm-lib.exe")))
            .FirstOrDefault(tools => fileExists(tools.ClangCl) && fileExists(tools.LldLink) && fileExists(tools.LlvmLib));
    }
}

/// <summary>
/// Arguments for clang-cl, lld-link and llvm-lib. They accept the MSVC options, so this builder changes only what
/// differs: dependency files, the target triple, link-time optimization and features the LLVM tools lack.
/// </summary>
public sealed class ClangClCommandBuilder : MsvcCommandBuilder
{
    // clang-cl does not write MSVC's JSON dependency files; it writes Make rules through the GCC-style options.
    public override CompilerDependencyFormat DependencyFormat => CompilerDependencyFormat.Make;

    public override string GetDependencyFilePath(string outputFile) => $"{outputFile}.d";

    public override IReadOnlyList<string> BuildCompileArguments(CompileRequest request, string dependencyFile)
    {
        var args = base.BuildCompileArguments(request, dependencyFile).ToList();

        var dependencyIndex = args.FindIndex(arg => arg.StartsWith("/sourceDependencies", StringComparison.Ordinal));
        string[] dependencyArgs = ["/clang:-MMD", $"/clang:-MF\"{dependencyFile}\"", $"/clang:-MT\"{request.OutputFile}\""];
        if (dependencyIndex >= 0)
        {
            args.RemoveAt(dependencyIndex);
            args.InsertRange(dependencyIndex, dependencyArgs);
        }

        // An explicit target lets one clang-cl build for x64, x86 and ARM64, whichever it runs on.
        if (GetTargetTriple(Architecture) is { } triple) args.Insert(1, $"--target={triple}");
        return args;
    }

    // llvm-lib has no link-time code generation stage to announce; bitcode objects are archived as they are.
    public override IReadOnlyList<string> BuildArchiveArguments(ArchiveRequest request) =>
        base.BuildArchiveArguments(request).Where(arg => arg != "/LTCG").ToList();

    public override IReadOnlyList<string> GetUnsupportedSettings(CodeGenerationSettings settings)
    {
        var unsupported = new List<string>();
        if (settings.Sanitizers != Sanitizers.None)
            unsupported.Add("Sanitizers are not supported with clang-cl; build them with MSVC (address) or a Clang toolchain.");
        if (settings.ProfileGuidedOptimization != ProfileGuidedOptimization.None)
            unsupported.Add("Profile-guided optimization is not supported with clang-cl; use MSVC or a Clang toolchain.");
        if (settings.Coverage)
            unsupported.Add("Code coverage is not supported with clang-cl; build coverage with a Clang or GCC toolchain.");
        return unsupported;
    }

    // ThinLTO instead of /GL, which clang-cl maps to full LTO; lld-link optimizes bitcode objects without /LTCG.
    protected override IEnumerable<string> GetCodeGenerationCompilerFlags(CodeGenerationSettings settings)
    {
        if (settings.LinkTimeOptimization) yield return "-flto=thin";
    }

    protected override IEnumerable<string> GetCodeGenerationLinkerFlags(CodeGenerationSettings settings) => [];

    // lld-link always links in full.
    protected override bool UsesIncrementalLinking(LinkRequest request) => false;

    // clang-cl's /Wall is -Weverything; the closest to MSVC's "all warnings" is /W4 (-Wall -Wextra) and -Wpedantic.
    protected override string GetWarningLevelFlag(WarningLevel warningLevel) =>
        warningLevel == WarningLevel.EnableAll ? "/W4 -Wpedantic" : base.GetWarningLevelFlag(warningLevel);

    private static string? GetTargetTriple(TargetArchitecture architecture) => architecture switch
    {
        TargetArchitecture.X64 => "x86_64-pc-windows-msvc",
        TargetArchitecture.X86 => "i686-pc-windows-msvc",
        TargetArchitecture.ARM64 => "aarch64-pc-windows-msvc",
        _ => null
    };
}
