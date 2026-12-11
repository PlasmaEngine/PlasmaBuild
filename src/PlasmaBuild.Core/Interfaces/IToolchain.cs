// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Interfaces;

/// <summary>
/// Describes a platform's compiler, linker and archiver. Each platform implements its own toolchain; the tool
/// arguments come from its <see cref="CommandBuilder"/>, and the action graph runs the tools.
/// </summary>
public interface IToolchain
{
    /// <summary>
    /// Platform this toolchain targets.
    /// </summary>
    TargetPlatform Platform { get; }
    
    /// <summary>
    /// Architecture this toolchain targets.
    /// </summary>
    TargetArchitecture Architecture { get; }
    
    /// <summary>
    /// Display name of the toolchain.
    /// </summary>
    string Name { get; }
    
    /// <summary>
    /// Version of the toolchain.
    /// </summary>
    string Version { get; }
    
    /// <summary>
    /// Path to the compiler executable.
    /// </summary>
    string CompilerPath { get; }
    
    /// <summary>
    /// Path to the linker executable.
    /// </summary>
    string LinkerPath { get; }
    
    /// <summary>
    /// Path to the archiver (static library creator) executable.
    /// </summary>
    string ArchiverPath { get; }
    
    /// <summary>
    /// Optional sysroot path for cross-compilation.
    /// </summary>
    string? SysrootPath { get; }

    /// <summary>
    /// Gets the object file extension for this toolchain.
    /// </summary>
    string ObjectFileExtension { get; }
    
    /// <summary>
    /// Gets the static library extension for this toolchain.
    /// </summary>
    string StaticLibraryExtension { get; }
    
    /// <summary>
    /// Gets the shared library extension for this toolchain.
    /// </summary>
    string SharedLibraryExtension { get; }
    
    /// <summary>
    /// Gets the executable extension for this toolchain.
    /// </summary>
    string ExecutableExtension { get; }

    /// <summary>
    /// Gets environment variables required for this toolchain (e.g., INCLUDE, LIB paths for MSVC).
    /// </summary>
    IReadOnlyDictionary<string, string> Environment { get; }

    /// <summary>
    /// Produces the compile, link and archive arguments used by the action graph.
    /// Defaults to MSVC-style arguments for Windows and Clang-style arguments otherwise.
    /// </summary>
    IToolCommandBuilder CommandBuilder => Platform == TargetPlatform.Windows
        ? new MsvcCommandBuilder { Architecture = Architecture }
        : new ClangCommandBuilder();

    /// <summary>
    /// The Windows resource compiler that turns modules' <c>.rc</c> scripts into <c>.res</c> files for the linker,
    /// or null when the toolchain does not compile resource scripts.
    /// </summary>
    string? ResourceCompilerPath => null;

    /// <summary>
    /// File name of the library that dependents link against for a library target. Defaults to the
    /// output name with the static library extension (a Windows import library or a static archive).
    /// </summary>
    string GetImportLibraryFileName(string outputName, TargetType targetType) =>
        outputName + StaticLibraryExtension;

    /// <summary>
    /// Assembles the assembly sources modules list, or null when the toolchain has no assembler.
    /// </summary>
    IAssembler? Assembler => null;
}

/// <summary>
/// Request to compile a source file.
/// </summary>
public sealed class CompileRequest
{
    public required string SourceFile { get; init; }
    public required string OutputFile { get; init; }
    public required BuildConfiguration Configuration { get; init; }
    public IReadOnlyList<string> IncludePaths { get; init; } = [];
    public IReadOnlyList<string> Definitions { get; init; } = [];
    public IReadOnlyList<string> AdditionalFlags { get; init; } = [];
    public CppStandard CppStandard { get; init; } = CppStandard.Cpp20;
    public OptimizationLevel Optimization { get; init; } = OptimizationLevel.Debug;
    public WarningLevel WarningLevel { get; init; } = WarningLevel.Level4;
    public bool TreatWarningsAsErrors { get; init; } = false;
    public bool EnableRTTI { get; init; } = true;
    public bool EnableExceptions { get; init; } = true;
    public bool GenerateDebugInfo { get; init; } = true;
    public string? PrecompiledHeader { get; init; }
    /// <summary>
    /// Header included to create or consume the PCH. MSVC requires the same header
    /// name for /Yc and /Yu; this is distinct from the compiled .pch file path.
    /// </summary>
    public string? PrecompiledHeaderInclude { get; init; }
    public bool CreatePrecompiledHeader { get; init; } = false;

    /// <summary>
    /// Code generation settings of the target the source is compiled for.
    /// </summary>
    public CodeGenerationSettings CodeGeneration { get; init; } = CodeGenerationSettings.Default;
}

/// <summary>
/// Request to link object files.
/// </summary>
public sealed class LinkRequest
{
    public required IReadOnlyList<string> ObjectFiles { get; init; }
    public required string OutputFile { get; init; }
    public required TargetType OutputType { get; init; }
    public required BuildConfiguration Configuration { get; init; }
    public IReadOnlyList<string> LibraryPaths { get; init; } = [];
    public IReadOnlyList<string> Libraries { get; init; } = [];
    public IReadOnlyList<string> SystemLibraries { get; init; } = [];
    public IReadOnlyList<string> Frameworks { get; init; } = [];
    public IReadOnlyList<string> AdditionalFlags { get; init; } = [];
    public bool GenerateDebugInfo { get; init; } = true;
    public bool IncrementalLinking { get; init; } = true;

    /// <summary>
    /// Whether a shared library records its file name as its <c>SONAME</c> on toolchains that write one.
    /// </summary>
    public bool WriteSoname { get; init; } = true;

    /// <summary>
    /// Code generation settings of the target being linked, including link-time optimization.
    /// </summary>
    public CodeGenerationSettings CodeGeneration { get; init; } = CodeGenerationSettings.Default;

    /// <summary>
    /// What the linked modules add to a WebAssembly link (see <see cref="Rules.ModuleRules.WebAssemblySettings"/>).
    /// </summary>
    public WebAssemblyLinkInputs WebAssembly { get; init; } = WebAssemblyLinkInputs.Empty;
}

/// <summary>
/// JavaScript files and exported functions the modules of a WebAssembly program add to its link. Paths are absolute.
/// </summary>
public sealed record WebAssemblyLinkInputs
{
    public static WebAssemblyLinkInputs Empty { get; } = new();

    public IReadOnlyList<string> JsLibraries { get; init; } = [];
    public IReadOnlyList<string> PreJs { get; init; } = [];
    public IReadOnlyList<string> PostJs { get; init; } = [];
    public IReadOnlyList<string> ExportedFunctions { get; init; } = [];
}

/// <summary>
/// Request to create a static library.
/// </summary>
public sealed class ArchiveRequest
{
    public required IReadOnlyList<string> ObjectFiles { get; init; }
    public required string OutputFile { get; init; }
    public IReadOnlyList<string> AdditionalFlags { get; init; } = [];

    /// <summary>
    /// Code generation settings of the target being archived.
    /// </summary>
    public CodeGenerationSettings CodeGeneration { get; init; } = CodeGenerationSettings.Default;
}
