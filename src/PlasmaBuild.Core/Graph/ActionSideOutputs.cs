// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Files compile and link actions may write next to their declared outputs. The list may name files a particular
/// command does not write; the build cache keeps only side outputs an execution actually wrote.
/// </summary>
internal static class ActionSideOutputs
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// MSVC writes a compiler program database next to the object when debug information is not embedded.
    /// </summary>
    public static IReadOnlyList<string> ForCompile(IToolCommandBuilder builder, CompileRequest request)
    {
        if (builder is not MsvcCommandBuilder || !request.GenerateDebugInfo)
            return [];

        return Except(request.OutputFile, [Path.ChangeExtension(request.OutputFile, ".pdb")]);
    }

    /// <summary>
    /// Windows linkers write the program database, the import library and exports file of a module with exports,
    /// and the incremental link state beside the linked module. Other toolchains name their own
    /// (<see cref="IToolCommandBuilder.GetLinkSideOutputs"/>).
    /// </summary>
    public static IReadOnlyList<string> ForLink(IToolCommandBuilder builder, LinkRequest request) =>
        Except(request.OutputFile,
        [
            Path.ChangeExtension(request.OutputFile, ".pdb"),
            Path.ChangeExtension(request.OutputFile, ".lib"),
            Path.ChangeExtension(request.OutputFile, ".exp"),
            Path.ChangeExtension(request.OutputFile, ".ilk"),
            .. builder.GetLinkSideOutputs(request)
        ]);

    private static IReadOnlyList<string> Except(string output, IEnumerable<string> candidates) =>
        candidates.Where(candidate => !PathComparer.Equals(candidate, output)).ToList();
}
