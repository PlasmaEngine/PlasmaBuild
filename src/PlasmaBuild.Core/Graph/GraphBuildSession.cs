// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// State shared by every action graph built in one build invocation. Targets share headers, sources and the
/// compiler binary, so one session lists each directory, checks each header and hashes each file once for all
/// of them instead of once per target. Pass the same session to every <see cref="ActionGraphBuilder"/> of a build.
/// </summary>
public sealed class GraphBuildSession
{
    /// <summary>
    /// Creates a session whose file hashing uses <paramref name="digestCalculator"/> on up to
    /// <paramref name="maxParallelism"/> threads.
    /// </summary>
    public GraphBuildSession(IDigestCalculator digestCalculator, int maxParallelism)
    {
        Snapshot = new BuildInputSnapshot(digestCalculator, maxParallelism);
    }

    internal BuildInputSnapshot Snapshot { get; }

    // The settings each module is compiled with, by module name and settings hash, with the first target that used them.
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, (string Target, ModuleCompileSettings Settings)>> _moduleSettings =
        new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string Module, string First, string Second), byte> _reportedDifferences = new();

    /// <summary>
    /// Records that <paramref name="target"/> compiles a module with <paramref name="settings"/> and returns a
    /// warning for each other target of this build that compiles the module with different settings. Each pair of
    /// different settings is reported once per build.
    /// </summary>
    internal IReadOnlyList<GraphDiagnostic> RegisterModuleSettings(string target, ModuleCompileSettings settings, string? ruleFile)
    {
        var variants = _moduleSettings.GetOrAdd(settings.ModuleName, _ => new(StringComparer.Ordinal));
        variants.TryAdd(settings.Hash, (target, settings));

        var diagnostics = new List<GraphDiagnostic>();
        foreach (var (hash, (otherTarget, otherSettings)) in variants.OrderBy(variant => variant.Key, StringComparer.Ordinal))
        {
            var pair = string.CompareOrdinal(hash, settings.Hash) < 0 ? (hash, settings.Hash) : (settings.Hash, hash);
            if (hash == settings.Hash || !_reportedDifferences.TryAdd((settings.ModuleName, pair.Item1, pair.Item2), 0))
            {
                continue;
            }

            var differences = otherSettings.DescribeDifferences(settings, otherTarget, target);
            diagnostics.Add(new GraphDiagnostic(
                GraphDiagnostic.ModuleSettingsDiffer,
                $"Module '{settings.ModuleName}' is compiled with different settings for targets '{otherTarget}' and " +
                $"'{target}', so it is compiled once for each. {string.Join(". ", differences)}. Give the targets the " +
                "same settings for this module to compile it once.",
                ruleFile));
        }

        return diagnostics;
    }
}
