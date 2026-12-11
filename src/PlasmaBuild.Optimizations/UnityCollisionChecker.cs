// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using PlasmaBuild.Core.Graph;

namespace PlasmaBuild.Optimizations;

/// <summary>
/// Finds names that clash when the sources of one unity batch are compiled as a single translation unit: file-local
/// definitions (static functions and variables, namespace-scope constants, anonymous-namespace declarations) that
/// two sources both define, and macros that one source leaves defined and a later source defines differently.
/// The scan is lexical (see <see cref="SourceSymbolScanner"/>), so findings are warnings, not errors. Rename the
/// file-local name, <c>#undef</c> the macro at the end of the file that defines it, or list one of the files in
/// <c>UnityBuildExclusions</c>.
/// </summary>
public sealed class UnityCollisionChecker
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly ConcurrentDictionary<string, (DateTime Timestamp, long Size, SourceSymbols Symbols)> _scans = new(PathComparer);

    /// <summary>
    /// Checks one unity batch. <paramref name="files"/> are in the order the unity file includes them.
    /// </summary>
    /// <param name="batchName">The unity file name, used in messages.</param>
    /// <param name="files">The batch's sources, in include order.</param>
    public IReadOnlyList<GraphDiagnostic> Check(string batchName, IReadOnlyList<string> files)
    {
        var diagnostics = new List<GraphDiagnostic>();
        var symbols = files.Select(file => (File: file, Symbols: GetSymbols(file))).Where(entry => entry.Symbols != null).ToList();

        // File-local names: the first definition is the one the later ones clash with.
        var firstDefinitions = new Dictionary<string, List<(string File, FileLocalDefinition Definition)>>(StringComparer.Ordinal);
        foreach (var (file, fileSymbols) in symbols)
        {
            var isC = string.Equals(Path.GetExtension(file), ".c", StringComparison.OrdinalIgnoreCase);
            foreach (var definition in fileSymbols!.Definitions.DistinctBy(definition => (definition.Key, definition.Parameters)))
            {
                if (!firstDefinitions.TryGetValue(definition.Key, out var earlier))
                {
                    firstDefinitions[definition.Key] = [(file, definition)];
                    continue;
                }

                var clash = earlier.FirstOrDefault(entry =>
                    !PathComparer.Equals(entry.File, file) &&
                    (isC || entry.Definition.Kind != "function" || definition.Kind != "function" ||
                     entry.Definition.Parameters == definition.Parameters));
                if (clash.File != null)
                {
                    diagnostics.Add(new GraphDiagnostic(
                        GraphDiagnostic.UnityFileLocalCollision,
                        $"'{definition.Name}' ({definition.Kind}) is also defined file-locally in " +
                        $"{clash.File}({clash.Definition.Line}); both are compiled in unity file {batchName}. " +
                        "Give one a unique name or exclude one file from unity builds.",
                        file,
                        definition.Line));
                }

                earlier.Add((file, definition));
            }
        }

        // Macros: one a file leaves defined is still defined in every later file of the batch.
        var active = new Dictionary<string, (string File, int Line, string Body)>(StringComparer.Ordinal);
        foreach (var (file, fileSymbols) in symbols)
        {
            foreach (var macro in fileSymbols!.Macros)
            {
                if (!macro.UndefinedFirst && macro.FirstDefinitionLine > 0 &&
                    active.TryGetValue(macro.Name, out var previous) &&
                    !string.Equals(previous.Body, macro.FirstDefinitionBody, StringComparison.Ordinal))
                {
                    diagnostics.Add(new GraphDiagnostic(
                        GraphDiagnostic.UnityMacroRedefinition,
                        $"macro '{macro.Name}' is redefined differently; {previous.File}({previous.Line}) defines it " +
                        $"without #undef and both are compiled in unity file {batchName}. " +
                        "#undef it at the end of that file or give the macros different names.",
                        file,
                        macro.FirstDefinitionLine));
                }

                if (macro.LeakingDefinitionLine > 0)
                {
                    active[macro.Name] = (file, macro.LeakingDefinitionLine, macro.LeakingDefinitionBody!);
                }
                else
                {
                    active.Remove(macro.Name);
                }
            }
        }

        return diagnostics;
    }

    private SourceSymbols? GetSymbols(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                return null;
            }

            if (_scans.TryGetValue(file, out var cached) && cached.Timestamp == info.LastWriteTimeUtc && cached.Size == info.Length)
            {
                return cached.Symbols;
            }

            var symbols = SourceSymbolScanner.Scan(File.ReadAllText(file));
            _scans[file] = (info.LastWriteTimeUtc, info.Length, symbols);
            return symbols;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
