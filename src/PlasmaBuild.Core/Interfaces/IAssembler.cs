// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Interfaces;

/// <summary>
/// Assembles assembly-language sources into object files for a toolchain.
/// </summary>
public interface IAssembler
{
    /// <summary>
    /// Path of the assembler executable.
    /// </summary>
    string ToolPath { get; }

    /// <summary>
    /// How the assembler tokenizes response files, or null when it takes its arguments on the command line.
    /// </summary>
    ResponseFileQuoting? ResponseFileQuoting { get; }

    /// <summary>
    /// Whether the assembler takes <paramref name="sourceFile"/> (by extension).
    /// </summary>
    bool CanAssemble(string sourceFile);

    /// <summary>
    /// Format of the include dependency file written for <paramref name="sourceFile"/>, or null when none is written
    /// and the source and command line alone decide whether it is assembled again.
    /// </summary>
    CompilerDependencyFormat? GetDependencyFormat(string sourceFile);

    /// <summary>
    /// Path of the dependency file written alongside <paramref name="outputFile"/>.
    /// </summary>
    string GetDependencyFilePath(string outputFile);

    /// <summary>
    /// Arguments for assembling one source file. <paramref name="dependencyFile"/> is null when
    /// <see cref="GetDependencyFormat"/> is.
    /// </summary>
    IReadOnlyList<string> BuildAssembleArguments(AssembleRequest request, string? dependencyFile);
}

/// <summary>
/// Request to assemble one source file.
/// </summary>
public sealed class AssembleRequest
{
    public required string SourceFile { get; init; }
    public required string OutputFile { get; init; }
    public required BuildConfiguration Configuration { get; init; }
    public IReadOnlyList<string> IncludePaths { get; init; } = [];

    /// <summary>
    /// Preprocessor definitions, for assemblers that run the C preprocessor. Others ignore them.
    /// </summary>
    public IReadOnlyList<string> Definitions { get; init; } = [];

    public bool GenerateDebugInfo { get; init; } = true;
    public IReadOnlyList<string> AdditionalFlags { get; init; } = [];
}
