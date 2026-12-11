// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Toolchains;

public partial class ClangCommandBuilder
{
    /// <summary>
    /// Whether <paramref name="sourceFile"/> is assembly the compiler driver assembles: <c>.S</c>, which goes
    /// through the C preprocessor, or <c>.s</c>, which does not.
    /// </summary>
    public static bool IsAssemblySource(string sourceFile) => Path.GetExtension(sourceFile) is ".S" or ".s";

    /// <summary>
    /// Whether <paramref name="sourceFile"/> is assembly that goes through the C preprocessor (<c>.S</c>).
    /// </summary>
    public static bool IsPreprocessedAssemblySource(string sourceFile) => Path.GetExtension(sourceFile) == ".S";

    /// <summary>
    /// Arguments for assembling a <c>.S</c> or <c>.s</c> file with the compiler driver. Preprocessed sources get the
    /// include paths, definitions and an include dependency file; <paramref name="dependencyFile"/> is null otherwise.
    /// </summary>
    public virtual IReadOnlyList<string> BuildAssembleArguments(AssembleRequest request, string? dependencyFile)
    {
        var preprocessed = IsPreprocessedAssemblySource(request.SourceFile);
        var args = new List<string>();
        AddTargetArguments(args);

        args.Add("-c");
        args.Add($"-o \"{request.OutputFile}\"");
        args.Add(preprocessed ? "-x assembler-with-cpp" : "-x assembler");
        args.Add($"\"{request.SourceFile}\"");
        if (preprocessed && dependencyFile != null)
        {
            args.Add("-MMD");
            args.Add($"-MF \"{dependencyFile}\"");
            args.Add($"-MT \"{request.OutputFile}\"");
        }

        if (request.GenerateDebugInfo) args.Add("-g");

        foreach (var include in request.IncludePaths)
            args.Add($"-I\"{include}\"");

        if (preprocessed)
        {
            foreach (var definition in PlatformDefinitions)
                args.Add($"-D{definition}");

            foreach (var definition in request.Definitions)
                args.Add($"-D{definition}");
        }

        args.AddRange(request.AdditionalFlags);
        return args;
    }
}

/// <summary>
/// Assembles <c>.S</c> and <c>.s</c> files with a Clang or GCC compiler driver.
/// </summary>
public sealed class ClangAssembler(string toolPath, ClangCommandBuilder commandBuilder) : IAssembler
{
    public string ToolPath { get; } = toolPath;

    public ResponseFileQuoting? ResponseFileQuoting => commandBuilder.ResponseFileQuoting;

    public bool CanAssemble(string sourceFile) => ClangCommandBuilder.IsAssemblySource(sourceFile);

    public CompilerDependencyFormat? GetDependencyFormat(string sourceFile) =>
        ClangCommandBuilder.IsPreprocessedAssemblySource(sourceFile) ? commandBuilder.DependencyFormat : null;

    public string GetDependencyFilePath(string outputFile) => commandBuilder.GetDependencyFilePath(outputFile);

    public IReadOnlyList<string> BuildAssembleArguments(AssembleRequest request, string? dependencyFile) =>
        commandBuilder.BuildAssembleArguments(request, dependencyFile);
}
