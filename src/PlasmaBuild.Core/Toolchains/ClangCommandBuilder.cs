// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Toolchains;

/// <summary>
/// Builds arguments for Clang/GCC-style compilers and linkers and <c>ar</c>-style archivers.
/// </summary>
/// <remarks>
/// Cross-compiling toolchains set <see cref="TargetTriple"/> and <see cref="Sysroot"/>, and
/// may add definitions, flags and default libraries through the <c>Platform*</c> collections
/// or override the virtual members.
/// </remarks>
public partial class ClangCommandBuilder : IToolCommandBuilder
{
    /// <summary>
    /// Target triple passed as <c>--target</c>, or null for the compiler's default target.
    /// </summary>
    public string? TargetTriple { get; init; }

    /// <summary>
    /// Sysroot passed as <c>--sysroot</c>, or null for none.
    /// </summary>
    public string? Sysroot { get; init; }

    /// <summary>
    /// Whether to compile with <c>-fPIC</c>.
    /// </summary>
    public bool PositionIndependentCode { get; init; }

    /// <summary>
    /// Whether to pass <c>-frtti</c> and <c>-fexceptions</c> when a module enables them, for compiler
    /// drivers that turn them off by default (common in console SDKs).
    /// </summary>
    public bool ExplicitlyEnableLanguageFeatures { get; init; }

    /// <summary>
    /// Whether shared libraries record their file name as their ELF <c>SONAME</c> (<c>-Wl,-soname</c>), unless the
    /// link request turns it off. Set by toolchains whose linker writes ELF (Linux, FreeBSD, Android).
    /// </summary>
    public bool WriteSoname { get; init; }

    /// <summary>
    /// Definitions added to every compile, before module definitions.
    /// </summary>
    public List<string> PlatformDefinitions { get; } = [];

    /// <summary>
    /// Compiler flags added to every compile, before module flags.
    /// </summary>
    public List<string> PlatformCompilerFlags { get; } = [];

    /// <summary>
    /// Libraries linked into every executable and shared library.
    /// </summary>
    public List<string> PlatformLibraries { get; } = [];

    /// <summary>
    /// Linker flags added to every link, before module flags.
    /// </summary>
    public List<string> PlatformLinkerFlags { get; } = [];

    public virtual CompilerDependencyFormat DependencyFormat => CompilerDependencyFormat.Make;

    /// <summary>
    /// How the tools tokenize response files: the host's rules (<see cref="ResponseFileFormatter.HostQuoting"/>),
    /// whatever the target. Cross-compiling for Android or Apple platforms from Linux or macOS uses GNU rules;
    /// Windows-hosted drivers that use GNU rules override this.
    /// </summary>
    public virtual ResponseFileQuoting ResponseFileQuoting => ResponseFileFormatter.HostQuoting;

    public virtual string GetDependencyFilePath(string outputFile) => $"{outputFile}.d";

    public virtual IReadOnlyList<string> BuildCompileArguments(CompileRequest request, string dependencyFile)
    {
        var args = new List<string>();
        AddTargetArguments(args);

        args.Add("-c");
        args.Add($"-o \"{request.OutputFile}\"");
        if (request.CreatePrecompiledHeader)
        {
            args.Add("-x c++-header");
        }
        else if (IsCSource(request.SourceFile))
        {
            // The compiler is usually the C++ driver, which would otherwise compile .c files as C++.
            args.Add("-x c");
        }

        args.Add($"\"{request.SourceFile}\"");
        args.Add("-MMD");
        args.Add($"-MF \"{dependencyFile}\"");
        args.Add($"-MT \"{request.OutputFile}\"");

        args.Add(IsCSource(request.SourceFile) ? GetCLanguageStandardFlag() : GetLanguageStandardFlag(request.CppStandard));
        args.Add(GetOptimizationFlag(request.Optimization));

        if (request.GenerateDebugInfo) args.Add("-g");
        if (!request.EnableRTTI) args.Add("-fno-rtti");
        else if (ExplicitlyEnableLanguageFeatures) args.Add("-frtti");
        if (!request.EnableExceptions) args.Add("-fno-exceptions");
        else if (ExplicitlyEnableLanguageFeatures) args.Add("-fexceptions");
        args.AddRange(GetWarningLevelFlags(request.WarningLevel));
        if (request.TreatWarningsAsErrors) args.Add("-Werror");
        if (PositionIndependentCode) args.Add("-fPIC");
        // Development is optimised but profiled; frame pointers keep its call stacks cheap and reliable to walk. The
        // address sanitizer needs them for useful reports in any configuration.
        if (request.Configuration is BuildConfiguration.Debug or BuildConfiguration.Development ||
            request.CodeGeneration.Sanitizers.HasFlag(Sanitizers.Address))
            args.Add("-fno-omit-frame-pointer");
        if (request.CodeGeneration.HideSymbolsByDefault)
        {
            args.Add("-fvisibility=hidden");
            if (IsCxxSource(request)) args.Add("-fvisibility-inlines-hidden");
        }

        args.AddRange(GetCodeGenerationFlags(request.CodeGeneration, link: false));

        foreach (var include in request.IncludePaths)
            args.Add($"-I\"{include}\"");

        foreach (var definition in ConfigurationFlags.GetDefinitions(request.Configuration))
            args.Add($"-D{definition}");

        foreach (var definition in PlatformDefinitions)
            args.Add($"-D{definition}");

        foreach (var definition in request.Definitions)
            args.Add($"-D{definition}");

        if (!request.CreatePrecompiledHeader && request.PrecompiledHeader != null)
        {
            args.Add(GetPrecompiledHeaderUseArgument(request));
        }

        args.AddRange(PlatformCompilerFlags);
        args.AddRange(request.AdditionalFlags);
        return args;
    }

    public virtual IReadOnlyList<string> BuildLinkArguments(LinkRequest request)
    {
        var args = new List<string>();
        AddTargetArguments(args);

        args.Add($"-o \"{request.OutputFile}\"");

        if (request.OutputType == TargetType.SharedLibrary)
            args.Add("-shared");
        AddSonameArgument(args, request);

        if (request.GenerateDebugInfo) args.Add("-g");
        args.AddRange(GetCodeGenerationFlags(request.CodeGeneration, link: true));

        foreach (var libraryPath in request.LibraryPaths)
            args.Add($"-L\"{libraryPath}\"");

        foreach (var objectFile in request.ObjectFiles)
            args.Add($"\"{objectFile}\"");

        // A platform library may also be a module's system library; name it once.
        foreach (var library in request.Libraries.Concat(request.SystemLibraries).Concat(PlatformLibraries).Distinct(StringComparer.Ordinal))
            args.Add(FormatLibrary(library));

        foreach (var framework in request.Frameworks)
            args.Add($"-framework {framework}");

        args.AddRange(PlatformLinkerFlags);
        args.AddRange(request.AdditionalFlags);
        return args;
    }

    public virtual IReadOnlyList<string> BuildArchiveArguments(ArchiveRequest request)
    {
        var args = new List<string>
        {
            "rcs",
            $"\"{request.OutputFile}\""
        };

        foreach (var objectFile in request.ObjectFiles)
            args.Add($"\"{objectFile}\"");

        return args;
    }

    public virtual IReadOnlyList<string> GetUnsupportedSettings(CodeGenerationSettings settings) => [];

    public virtual string GetPrecompiledHeaderFileName(string header) => Path.GetFileNameWithoutExtension(header) + ".pch";

    public virtual IReadOnlyList<PostLinkCommand> GetPostLinkCommands(LinkRequest request) => [];

    public virtual IReadOnlyList<string> GetLinkSideOutputs(LinkRequest request) => [];

    public virtual IReadOnlyList<string> GetLinkInputFiles(LinkRequest request) => [];

    /// <summary>
    /// Flags for the target's sanitizers, link-time optimization, profile-guided optimization and coverage. The
    /// driver needs most of them at link time too, to add the matching runtime libraries.
    /// </summary>
    protected virtual IEnumerable<string> GetCodeGenerationFlags(CodeGenerationSettings settings, bool link)
    {
        if (settings.LinkTimeOptimization)
            yield return LinkTimeOptimizationFlag;

        if (settings.Sanitizers != Sanitizers.None)
            yield return $"-fsanitize={string.Join(",", GetSanitizerNames(settings.Sanitizers))}";

        switch (settings.ProfileGuidedOptimization)
        {
            case ProfileGuidedOptimization.Generate:
                yield return settings.ProfilePath == null ? "-fprofile-generate" : $"-fprofile-generate=\"{settings.ProfilePath}\"";
                break;
            case ProfileGuidedOptimization.Use when !link:
                yield return $"-fprofile-use=\"{settings.ProfilePath}\"";
                break;
        }

        if (settings.Coverage)
        {
            foreach (var flag in GetCoverageFlags(link))
                yield return flag;
        }
    }

    /// <summary>
    /// Flag that enables link-time optimization, at compile and link time.
    /// </summary>
    protected virtual string LinkTimeOptimizationFlag => "-flto=thin";

    /// <summary>
    /// Flags for source-based code coverage.
    /// </summary>
    protected virtual IReadOnlyList<string> GetCoverageFlags(bool link) =>
        link ? ["-fprofile-instr-generate"] : ["-fprofile-instr-generate", "-fcoverage-mapping"];

    /// <summary>
    /// The <c>-fsanitize</c> names of a set of sanitizers.
    /// </summary>
    protected static IEnumerable<string> GetSanitizerNames(Sanitizers sanitizers)
    {
        if (sanitizers.HasFlag(Sanitizers.Address)) yield return "address";
        if (sanitizers.HasFlag(Sanitizers.Undefined)) yield return "undefined";
        if (sanitizers.HasFlag(Sanitizers.Thread)) yield return "thread";
    }

    /// <summary>
    /// Adds <c>-Wl,-soname,&lt;file name&gt;</c> for a shared library when <see cref="WriteSoname"/> and
    /// <see cref="LinkRequest.WriteSoname"/> are set. Dependents linked against the library by path then record
    /// its file name, which the loader finds through their rpath, instead of the path it was linked from.
    /// </summary>
    protected virtual void AddSonameArgument(List<string> args, LinkRequest request)
    {
        if (!WriteSoname || !request.WriteSoname || request.OutputType != TargetType.SharedLibrary) return;

        var soname = $"-Wl,-soname,{Path.GetFileName(request.OutputFile)}";
        args.Add(soname.Contains(' ') ? $"\"{soname}\"" : soname);
    }

    /// <summary>
    /// Formats a library for the link line: file paths are passed through, bare names become <c>-l</c>.
    /// </summary>
    protected virtual string FormatLibrary(string library)
    {
        var isPath = Path.IsPathRooted(library) ||
            library.Contains('/') ||
            library.Contains('\\') ||
            Path.GetExtension(library) is ".a" or ".so" or ".o" or ".lib" or ".dylib" or ".tbd";
        return isPath ? $"\"{library}\"" : $"-l{library}";
    }

    /// <summary>
    /// Argument that consumes <see cref="CompileRequest.PrecompiledHeader"/>.
    /// </summary>
    protected virtual string GetPrecompiledHeaderUseArgument(CompileRequest request) =>
        $"-include-pch \"{request.PrecompiledHeader}\"";

    protected virtual void AddTargetArguments(List<string> args)
    {
        if (!string.IsNullOrEmpty(TargetTriple))
            args.Add($"--target={TargetTriple}");

        if (!string.IsNullOrEmpty(Sysroot))
            args.Add($"--sysroot=\"{Sysroot}\"");
    }

    protected virtual string GetLanguageStandardFlag(CppStandard standard) => standard switch
    {
        CppStandard.Cpp14 => "-std=c++14",
        CppStandard.Cpp17 => "-std=c++17",
        CppStandard.Cpp20 => "-std=c++20",
        CppStandard.Cpp23 => "-std=c++23",
        CppStandard.Latest => "-std=c++2b",
        _ => "-std=c++20"
    };

    /// <summary>
    /// Language standard used for C sources (<c>.c</c> files).
    /// </summary>
    protected virtual string GetCLanguageStandardFlag() => "-std=c17";

    /// <summary>
    /// Whether a source file is compiled as C rather than C++.
    /// </summary>
    protected static bool IsCSource(string sourceFile) =>
        string.Equals(Path.GetExtension(sourceFile), ".c", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a request compiles C++ or Objective-C++ (or a C++ precompiled header), which take C++-only flags.
    /// </summary>
    protected static bool IsCxxSource(CompileRequest request) =>
        request.CreatePrecompiledHeader || Path.GetExtension(request.SourceFile).ToLowerInvariant() is not (".c" or ".m");

    /// <summary>
    /// Warning flags for a module's warning level, graded like MSVC's <c>/W0</c> to <c>/Wall</c>: level 1 keeps the
    /// compiler's default warnings, levels 2 and 3 add <c>-Wall</c>, level 4 adds <c>-Wextra</c>, and all warnings
    /// add <c>-Wpedantic</c>.
    /// </summary>
    protected virtual IReadOnlyList<string> GetWarningLevelFlags(WarningLevel warningLevel) => warningLevel switch
    {
        WarningLevel.Off => ["-w"],
        WarningLevel.Level1 => [],
        WarningLevel.Level2 or WarningLevel.Level3 => ["-Wall"],
        WarningLevel.Level4 => ["-Wall", "-Wextra"],
        WarningLevel.EnableAll => ["-Wall", "-Wextra", "-Wpedantic"],
        _ => ["-Wall", "-Wextra"]
    };

    protected virtual string GetOptimizationFlag(OptimizationLevel optimization) => optimization switch
    {
        OptimizationLevel.Disabled => "-O0",
        OptimizationLevel.Debug => "-O0 -g",
        OptimizationLevel.Development => "-O1",
        OptimizationLevel.Shipping => "-O3",
        OptimizationLevel.Size => "-Os",
        OptimizationLevel.SizeAndSpeed => "-O2",
        _ => "-O0"
    };
}
