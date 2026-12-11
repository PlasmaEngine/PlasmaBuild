// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Describes a circular target dependency, naming the module dependency behind each inferred edge.
/// </summary>
internal static class TargetDependencyCycle
{
    /// <summary>
    /// The error message for a dependency path that ends by returning to a target already on it. The path is
    /// shortened to the cycle itself.
    /// </summary>
    public static string Describe(IReadOnlyList<string> path, IReadOnlyList<TargetRules> allTargets)
    {
        var start = path.ToList().FindIndex(name => name.Equals(path[^1], StringComparison.OrdinalIgnoreCase));
        var cycle = path.Skip(start).ToList();
        var steps = new List<string> { cycle[0] };
        var inferredEdges = new List<(TargetRules Target, InferredTargetDependency Dependency)>();
        for (var i = 1; i < cycle.Count; i++)
        {
            var from = allTargets.FirstOrDefault(target => target.Name.Equals(cycle[i - 1], StringComparison.OrdinalIgnoreCase));
            var inferred = from?.InferredTargetDependencies
                .FirstOrDefault(dependency => dependency.TargetName.Equals(cycle[i], StringComparison.OrdinalIgnoreCase));
            if (from != null && inferred != null)
            {
                inferredEdges.Add((from, inferred));
                steps.Add($"{cycle[i]} (inferred: {inferred.Reason})");
            }
            else
            {
                steps.Add(cycle[i]);
            }
        }

        var message = $"Circular target dependency detected: {string.Join(" -> ", steps)}";
        if (inferredEdges.Count == 0)
        {
            return message;
        }

        var targets = string.Join(", ", inferredEdges.Select(edge => $"'{edge.Target.Name}'").Distinct());
        return $"{message}. Inferred dependencies follow module dependencies: remove the module or explicit target " +
            $"dependency that closes the cycle, or set InferTargetDependencies = false on {targets} and list its target " +
            "dependencies by hand.";
    }
}
