// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Interfaces;

/// <summary>
/// Produces the tool arguments for compile, link and archive actions. Arguments are written
/// to response files, one entry per line, and passed to the toolchain's executables.
/// </summary>
public interface IToolCommandBuilder
{
    /// <summary>
    /// Format of the header dependency file the compiler writes.
    /// </summary>
    CompilerDependencyFormat DependencyFormat { get; }

    /// <summary>
    /// How the tools tokenize response files.
    /// </summary>
    ResponseFileQuoting ResponseFileQuoting => ResponseFileQuoting.Windows;

    /// <summary>
    /// Path of the dependency file written alongside <paramref name="outputFile"/>.
    /// </summary>
    string GetDependencyFilePath(string outputFile);

    /// <summary>
    /// Arguments for compiling one source file, or creating a precompiled header when
    /// <see cref="CompileRequest.CreatePrecompiledHeader"/> is set.
    /// </summary>
    IReadOnlyList<string> BuildCompileArguments(CompileRequest request, string dependencyFile);

    /// <summary>
    /// Arguments for linking an executable or shared library.
    /// </summary>
    IReadOnlyList<string> BuildLinkArguments(LinkRequest request);

    /// <summary>
    /// Arguments for creating a static library.
    /// </summary>
    IReadOnlyList<string> BuildArchiveArguments(ArchiveRequest request);

    /// <summary>
    /// File name of the precompiled header compiled from <paramref name="header"/>, inside the module's PCH folder.
    /// </summary>
    string GetPrecompiledHeaderFileName(string header) => Path.GetFileNameWithoutExtension(header) + ".pch";

    /// <summary>
    /// Code generation settings this toolchain cannot build, one message each; empty when all are supported.
    /// </summary>
    IReadOnlyList<string> GetUnsupportedSettings(CodeGenerationSettings settings) => [];

    /// <summary>
    /// Tools to run on the linked output of <paramref name="request"/>, such as extracting its debug information.
    /// Each runs after the link and again whenever the output changes.
    /// </summary>
    IReadOnlyList<PostLinkCommand> GetPostLinkCommands(LinkRequest request) => [];

    /// <summary>
    /// Files the link of <paramref name="request"/> may write next to its output, such as the <c>.wasm</c> and
    /// <c>.html</c> of a WebAssembly program. The build cache keeps the ones a link actually wrote.
    /// </summary>
    IReadOnlyList<string> GetLinkSideOutputs(LinkRequest request) => [];

    /// <summary>
    /// Files besides objects and libraries that the link of <paramref name="request"/> reads, such as JavaScript
    /// libraries or files packed into the output. Folders stand for every file under them. A change to any relinks.
    /// </summary>
    IReadOnlyList<string> GetLinkInputFiles(LinkRequest request) => [];
}

/// <summary>
/// A tool run on a linked binary after the link.
/// </summary>
/// <param name="Description">What the command does, shown in the build output.</param>
/// <param name="ToolPath">The tool to run.</param>
/// <param name="Arguments">The tool's arguments, quoted for the command line.</param>
/// <param name="Outputs">The files the tool writes; each must be a file, not a folder.</param>
public sealed record PostLinkCommand(
    string Description,
    string ToolPath,
    IReadOnlyList<string> Arguments,
    IReadOnlyList<string> Outputs);
