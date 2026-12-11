// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Toolchains;

/// <summary>
/// The Microsoft Macro Assembler: <c>ml64.exe</c> for x64 and <c>ml.exe</c> for x86, assembling <c>.asm</c> files.
/// </summary>
/// <remarks>
/// MASM does not run the C preprocessor and its symbols are case-insensitive, so the module's C and C++ definitions
/// are not passed; use <c>/D</c> in the module's assembler flags instead. Included files are not tracked.
/// </remarks>
public class MasmAssembler(string toolPath, bool safeExceptionHandlers = false) : IAssembler
{
    public string ToolPath { get; } = toolPath;

    /// <summary>
    /// Whether objects are marked as having safe exception handlers (<c>/safeseh</c>), which x86 images linked with
    /// <c>/SAFESEH</c> require.
    /// </summary>
    public bool SafeExceptionHandlers { get; } = safeExceptionHandlers;

    public ResponseFileQuoting? ResponseFileQuoting => Toolchains.ResponseFileQuoting.Windows;

    public bool CanAssemble(string sourceFile) =>
        string.Equals(Path.GetExtension(sourceFile), ".asm", StringComparison.OrdinalIgnoreCase);

    public CompilerDependencyFormat? GetDependencyFormat(string sourceFile) => null;

    public string GetDependencyFilePath(string outputFile) => $"{outputFile}.d";

    public virtual IReadOnlyList<string> BuildAssembleArguments(AssembleRequest request, string? dependencyFile)
    {
        var args = new List<string> { "/nologo", "/c", $"/Fo\"{request.OutputFile}\"" };
        if (request.GenerateDebugInfo) args.Add("/Zi");
        if (SafeExceptionHandlers) args.Add("/safeseh");

        foreach (var include in request.IncludePaths)
            args.Add($"/I\"{include}\"");

        args.AddRange(request.AdditionalFlags);
        // /Ta names the source whatever its extension; options after it would be ignored.
        args.Add($"/Ta\"{request.SourceFile}\"");
        return args;
    }
}

/// <summary>
/// The Microsoft ARM assembler, <c>armasm64.exe</c>, assembling <c>.asm</c> files for ARM64.
/// </summary>
/// <remarks>
/// armasm does not run the C preprocessor, so the module's C and C++ definitions are not passed; use
/// <c>-predefine</c> in the module's assembler flags instead. Included files are not tracked.
/// </remarks>
public class ArmasmAssembler(string toolPath) : IAssembler
{
    public string ToolPath { get; } = toolPath;

    public ResponseFileQuoting? ResponseFileQuoting => null;

    public bool CanAssemble(string sourceFile) =>
        string.Equals(Path.GetExtension(sourceFile), ".asm", StringComparison.OrdinalIgnoreCase);

    public CompilerDependencyFormat? GetDependencyFormat(string sourceFile) => null;

    public string GetDependencyFilePath(string outputFile) => $"{outputFile}.d";

    public virtual IReadOnlyList<string> BuildAssembleArguments(AssembleRequest request, string? dependencyFile)
    {
        var args = new List<string> { "-nologo" };
        if (request.GenerateDebugInfo) args.Add("-g");

        foreach (var include in request.IncludePaths)
            args.Add($"-i \"{include}\"");

        args.AddRange(request.AdditionalFlags);
        args.Add($"\"{request.SourceFile}\"");
        args.Add($"\"{request.OutputFile}\"");
        return args;
    }
}
