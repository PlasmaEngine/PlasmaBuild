// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Toolchains;

/// <summary>
/// Builds arguments for <c>cl.exe</c>, <c>link.exe</c> and <c>lib.exe</c>.
/// </summary>
/// <remarks>
/// Platforms built on MSVC (for example consoles from platform plugins) reuse this builder and add their own
/// definitions, flags and default libraries through the <c>Platform*</c> collections, or
/// override the virtual members for deeper changes.
/// </remarks>
public class MsvcCommandBuilder : IToolCommandBuilder
{
    /// <summary>
    /// Architecture the linker targets (<c>/MACHINE</c>); <see cref="TargetArchitecture.Unknown"/> lets the linker
    /// infer it from the objects.
    /// </summary>
    public TargetArchitecture Architecture { get; init; }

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

    /// <summary>
    /// Flags added to every static library archive.
    /// </summary>
    public List<string> PlatformArchiverFlags { get; } = [];

    public virtual CompilerDependencyFormat DependencyFormat => CompilerDependencyFormat.MsvcJson;

    public virtual string GetDependencyFilePath(string outputFile) => $"{outputFile}.deps.json";

    public virtual IReadOnlyList<string> BuildCompileArguments(CompileRequest request, string dependencyFile)
    {
        var args = new List<string>
        {
            "/nologo",
            "/c",
            $"/Fo\"{(request.CreatePrecompiledHeader ? Path.ChangeExtension(request.OutputFile, ".obj") : request.OutputFile)}\"",
            $"\"{request.SourceFile}\"",
            $"/sourceDependencies \"{dependencyFile}\"",
            GetLanguageStandardFlag(request.CppStandard),
            GetOptimizationFlag(request.Optimization)
        };

        if (request.GenerateDebugInfo)
        {
            if (request.CreatePrecompiledHeader || request.PrecompiledHeader != null)
            {
                // Embed debug information so parallel PCH consumers do not need
                // to serialize writes to the PCH creator's compiler PDB.
                args.Add("/Z7");
            }
            else
            {
                args.Add("/Zi");
                args.Add($"/Fd\"{Path.ChangeExtension(request.OutputFile, ".pdb")}\"");
            }
        }

        args.Add(GetWarningLevelFlag(request.WarningLevel));

        if (request.TreatWarningsAsErrors) args.Add("/WX");
        args.Add(request.EnableRTTI ? "/GR" : "/GR-");
        if (request.EnableExceptions) args.Add("/EHsc");

        args.Add(GetRuntimeLibraryFlag(request.Configuration, request.CodeGeneration.StaticRuntimeLibrary));

        foreach (var include in request.IncludePaths)
            args.Add($"/I\"{include}\"");

        foreach (var definition in ConfigurationFlags.GetDefinitions(request.Configuration))
            args.Add($"/D{definition}");

        foreach (var definition in PlatformDefinitions)
            args.Add($"/D{definition}");

        foreach (var definition in request.Definitions)
            args.Add($"/D{definition}");

        if (request.CreatePrecompiledHeader)
        {
            var header = request.PrecompiledHeaderInclude ?? request.SourceFile;
            args.Add($"/Yc\"{header}\"");
            args.Add($"/FI\"{header}\"");
            args.Add($"/Fp\"{request.OutputFile}\"");
        }
        else if (request.PrecompiledHeader != null)
        {
            var header = request.PrecompiledHeaderInclude ?? Path.ChangeExtension(request.PrecompiledHeader, ".h");
            args.Add($"/Yu\"{header}\"");
            args.Add($"/FI\"{header}\"");
            args.Add($"/Fp\"{request.PrecompiledHeader}\"");
        }

        args.AddRange(GetCodeGenerationCompilerFlags(request.CodeGeneration));
        args.AddRange(PlatformCompilerFlags);
        args.AddRange(request.AdditionalFlags);
        return args;
    }

    public virtual IReadOnlyList<string> BuildLinkArguments(LinkRequest request)
    {
        var args = new List<string>
        {
            "/nologo",
            $"/OUT:\"{request.OutputFile}\""
        };

        if (request.OutputType == TargetType.SharedLibrary)
            args.Add("/DLL");

        if (GetSubsystemFlag(request) is { } subsystem)
            args.Add(subsystem);

        if (request.GenerateDebugInfo)
        {
            args.Add("/DEBUG");
            args.Add($"/PDB:\"{Path.ChangeExtension(request.OutputFile, ".pdb")}\"");
        }

        var incremental = UsesIncrementalLinking(request);
        args.Add(incremental ? "/INCREMENTAL" : "/INCREMENTAL:NO");
        args.AddRange(GetConfigurationLinkerFlags(request, incremental));
        args.AddRange(GetCodeGenerationLinkerFlags(request.CodeGeneration));

        foreach (var libraryPath in request.LibraryPaths)
            args.Add($"/LIBPATH:\"{libraryPath}\"");

        foreach (var objectFile in request.ObjectFiles)
            args.Add($"\"{objectFile}\"");

        foreach (var library in request.Libraries)
            args.Add(library.EndsWith(".lib", StringComparison.OrdinalIgnoreCase) ? $"\"{library}\"" : $"{library}.lib");

        foreach (var library in request.SystemLibraries.Concat(PlatformLibraries))
            args.Add(library.EndsWith(".lib", StringComparison.OrdinalIgnoreCase) ? library : $"{library}.lib");

        args.AddRange(PlatformLinkerFlags);
        args.AddRange(request.AdditionalFlags);
        return args;
    }

    public virtual IReadOnlyList<string> BuildArchiveArguments(ArchiveRequest request)
    {
        var args = new List<string>
        {
            "/nologo",
            $"/OUT:\"{request.OutputFile}\""
        };

        foreach (var objectFile in request.ObjectFiles)
            args.Add($"\"{objectFile}\"");

        // Objects compiled with /GL hold intermediate code; the librarian has to know to keep it.
        if (UsesWholeProgramOptimization(request.CodeGeneration)) args.Add("/LTCG");

        args.AddRange(PlatformArchiverFlags);
        args.AddRange(request.AdditionalFlags);
        return args;
    }

    public virtual IReadOnlyList<string> GetUnsupportedSettings(CodeGenerationSettings settings)
    {
        var unsupported = new List<string>();
        if (settings.Sanitizers.HasFlag(Sanitizers.Undefined))
            unsupported.Add("MSVC has no undefined behaviour sanitizer; use the address sanitizer or a Clang toolchain.");
        if (settings.Sanitizers.HasFlag(Sanitizers.Thread))
            unsupported.Add("MSVC has no thread sanitizer; use a Clang toolchain.");
        if (settings.Coverage)
            unsupported.Add("Code coverage is not supported by the MSVC toolchain; build coverage with a Clang or GCC toolchain.");
        return unsupported;
    }

    /// <summary>
    /// Whether the code is compiled for whole-program optimization (<c>/GL</c>), which link-time and
    /// profile-guided optimization both need.
    /// </summary>
    protected static bool UsesWholeProgramOptimization(CodeGenerationSettings settings) =>
        settings.LinkTimeOptimization || settings.ProfileGuidedOptimization != ProfileGuidedOptimization.None;

    /// <summary>
    /// Compiler flags for the target's link-time optimization, profile-guided optimization and address sanitizer.
    /// </summary>
    protected virtual IEnumerable<string> GetCodeGenerationCompilerFlags(CodeGenerationSettings settings)
    {
        if (UsesWholeProgramOptimization(settings)) yield return "/GL";
        if (settings.Sanitizers.HasFlag(Sanitizers.Address)) yield return "/fsanitize=address";
    }

    /// <summary>
    /// Linker flags for the target's link-time and profile-guided optimization. The linker finds the address
    /// sanitizer's runtime libraries itself (<c>/INFERASANLIBS</c> is its default).
    /// </summary>
    protected virtual IEnumerable<string> GetCodeGenerationLinkerFlags(CodeGenerationSettings settings)
    {
        if (!UsesWholeProgramOptimization(settings)) yield break;

        yield return "/LTCG";
        switch (settings.ProfileGuidedOptimization)
        {
            case ProfileGuidedOptimization.Generate:
                yield return settings.ProfilePath == null ? "/GENPROFILE" : $"/GENPROFILE:PGD=\"{settings.ProfilePath}\"";
                break;
            case ProfileGuidedOptimization.Use:
                yield return $"/USEPROFILE:PGD=\"{settings.ProfilePath}\"";
                break;
        }
    }

    /// <summary>
    /// Whether the link is incremental. Release and Shipping never link incrementally, whatever the target asks for,
    /// and neither do links that generate code (link-time and profile-guided optimization) or use the address
    /// sanitizer, which the incremental linker does not support.
    /// </summary>
    protected virtual bool UsesIncrementalLinking(LinkRequest request) =>
        request.IncrementalLinking && !ConfigurationFlags.IsRelease(request.Configuration) &&
        !UsesWholeProgramOptimization(request.CodeGeneration) &&
        !request.CodeGeneration.Sanitizers.HasFlag(Sanitizers.Address);

    /// <summary>
    /// Linker flags that depend on the configuration and architecture: address space layout randomization, data
    /// execution prevention, the machine type, and removal and folding of unreferenced code in optimised links.
    /// </summary>
    protected virtual IEnumerable<string> GetConfigurationLinkerFlags(LinkRequest request, bool incremental)
    {
        // An incremental link cannot remove or fold functions, so the optimisations need a full link.
        if (!incremental && ConfigurationFlags.IsOptimized(request.Configuration))
        {
            yield return "/OPT:REF";
            yield return "/OPT:ICF";
        }

        yield return "/DYNAMICBASE";
        yield return "/NXCOMPAT";

        var machine = GetMachine(Architecture);
        if (machine != null) yield return $"/MACHINE:{machine}";
    }

    /// <summary>
    /// The <c>/MACHINE</c> value for an architecture, or null to let the linker infer it.
    /// </summary>
    protected static string? GetMachine(TargetArchitecture architecture) => architecture switch
    {
        TargetArchitecture.X64 => "X64",
        TargetArchitecture.X86 => "X86",
        TargetArchitecture.ARM64 => "ARM64",
        TargetArchitecture.ARMv7 => "ARM",
        _ => null
    };

    protected virtual string GetLanguageStandardFlag(CppStandard standard) => standard switch
    {
        CppStandard.Cpp14 => "/std:c++14",
        CppStandard.Cpp17 => "/std:c++17",
        CppStandard.Cpp20 => "/std:c++20",
        CppStandard.Cpp23 => "/std:c++latest",
        CppStandard.Latest => "/std:c++latest",
        _ => "/std:c++20"
    };

    protected virtual string GetOptimizationFlag(OptimizationLevel optimization) => optimization switch
    {
        OptimizationLevel.Disabled => "/Od",
        OptimizationLevel.Debug => "/Od",
        OptimizationLevel.Development => "/O1",
        OptimizationLevel.Shipping => "/O2",
        OptimizationLevel.Size => "/Os",
        OptimizationLevel.SizeAndSpeed => "/Ox",
        _ => "/Od"
    };

    protected virtual string GetWarningLevelFlag(WarningLevel warningLevel) => warningLevel switch
    {
        WarningLevel.Off => "/W0",
        WarningLevel.Level1 => "/W1",
        WarningLevel.Level2 => "/W2",
        WarningLevel.Level3 => "/W3",
        WarningLevel.Level4 => "/W4",
        WarningLevel.EnableAll => "/Wall",
        _ => "/W4"
    };

    /// <summary>
    /// The C runtime the code links against: the debug runtime in Debug, statically linked or from the runtime DLLs.
    /// </summary>
    protected virtual string GetRuntimeLibraryFlag(BuildConfiguration configuration, bool staticRuntime) =>
        (staticRuntime ? "/MT" : "/MD") + (configuration == BuildConfiguration.Debug ? "d" : "");

    /// <summary>
    /// The <c>/SUBSYSTEM</c> flag of an executable, or null to let the linker pick it from the entry point.
    /// </summary>
    protected static string? GetSubsystemFlag(LinkRequest request) =>
        request.OutputType != TargetType.Executable
            ? null
            : request.CodeGeneration.WindowsSubsystem switch
            {
                WindowsSubsystem.Console => "/SUBSYSTEM:CONSOLE",
                WindowsSubsystem.Windows => "/SUBSYSTEM:WINDOWS",
                _ => null
            };
}
