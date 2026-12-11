// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Platforms.Unix;

/// <summary>
/// Command builder for the host C++ driver on Linux and FreeBSD, which may be Clang or GCC.
/// </summary>
public sealed class UnixCommandBuilder : ClangCommandBuilder
{
    /// <summary>
    /// Whether the driver is GCC. GCC rejects <c>--target</c> and <c>-include-pch</c>.
    /// </summary>
    public bool IsGcc { get; init; }

    /// <summary>
    /// Whether to link with <c>-fuse-ld=lld</c>; set only when lld is installed.
    /// </summary>
    public bool UseLld { get; init; }

    // GCC has no ThinLTO; -flto=auto runs its link-time stage in parallel with the make jobserver or all cores.
    protected override string LinkTimeOptimizationFlag => IsGcc ? "-flto=auto" : base.LinkTimeOptimizationFlag;

    // GCC instruments for gcov; Clang uses its source-based coverage.
    protected override IReadOnlyList<string> GetCoverageFlags(bool link) =>
        IsGcc ? ["--coverage"] : base.GetCoverageFlags(link);

    public override IReadOnlyList<string> BuildLinkArguments(LinkRequest request)
    {
        var args = base.BuildLinkArguments(request).ToList();

        // Link only the shared libraries a target uses. Runtime-loaded plugins export nothing the target references,
        // so they stay out of its dependencies and are not loaded (and initialized) twice.
        var firstInputIndex = args.FindIndex(arg => arg.StartsWith("\"", StringComparison.Ordinal));
        args.Insert(firstInputIndex < 0 ? args.Count : firstInputIndex, "-Wl,--as-needed");
        if (UseLld) args.Add("-fuse-ld=lld");
        // Shared libraries the target links against are found next to it at run time.
        args.Add("-Wl,-rpath,$ORIGIN");
        args.Add("-pthread");
        if (ConfigurationFlags.IsRelease(request.Configuration))
        {
            // Removes the unreferenced functions and data that the compile put in sections of their own, as /OPT:REF
            // does for MSVC. Exported symbols of a shared library stay, because the linker keeps them as roots.
            args.Add("-Wl,--gc-sections");
            // A release binary without debug information also drops its symbol table.
            if (!request.GenerateDebugInfo) args.Add("-s");
        }

        return args;
    }

    // GCC has no -include-pch: it uses <header>.gch when it finds one in an include directory just before the header
    // itself. The precompiled header is therefore named <header>.gch, its folder is searched first, and consumers
    // include the header by name, so a .gch GCC cannot use falls back to the real header further down the path.
    public override string GetPrecompiledHeaderFileName(string header) =>
        IsGcc ? Path.GetFileName(header) + ".gch" : base.GetPrecompiledHeaderFileName(header);

    public override IReadOnlyList<string> BuildCompileArguments(CompileRequest request, string dependencyFile)
    {
        var args = base.BuildCompileArguments(request, dependencyFile).ToList();
        // Each function and data object gets a section of its own, so release links can drop the unreferenced ones
        // (--gc-sections). A precompiled header is built with the same flags as the sources that use it.
        if (ConfigurationFlags.IsRelease(request.Configuration))
        {
            args.Add("-ffunction-sections");
            args.Add("-fdata-sections");
        }

        if (IsGcc && !request.CreatePrecompiledHeader && request.PrecompiledHeader != null)
        {
            var firstInclude = args.FindIndex(arg => arg.StartsWith("-I", StringComparison.Ordinal));
            var pchDirectory = Path.GetDirectoryName(request.PrecompiledHeader) is { Length: > 0 } directory ? directory : ".";
            args.Insert(firstInclude < 0 ? args.Count : firstInclude, $"-I\"{pchDirectory}\"");
        }

        return args;
    }

    protected override string GetPrecompiledHeaderUseArgument(CompileRequest request) =>
        IsGcc
            ? $"-Winvalid-pch -include \"{Path.GetFileNameWithoutExtension(request.PrecompiledHeader!)}\""
            : base.GetPrecompiledHeaderUseArgument(request);

    protected override void AddTargetArguments(List<string> args)
    {
        if (!IsGcc) base.AddTargetArguments(args);
        else if (!string.IsNullOrEmpty(Sysroot)) args.Add($"--sysroot=\"{Sysroot}\"");
    }
}
