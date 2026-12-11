// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Connects a target's actions to its pre-build steps. Every action runs after every pre-build step, but a step
/// that runs only makes an action stale when the action consumes one of the step's declared outputs. Otherwise a
/// code generator that re-runs would recompile every translation unit of the target.
/// </summary>
internal static class PreBuildStepDependencies
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// Adds the dependencies of every non-step action in <paramref name="graph"/> on the pre-build steps.
    /// </summary>
    /// <param name="graph">The target's graph, before post-build steps are added.</param>
    /// <param name="preBuildActions">The target's pre-build step actions.</param>
    /// <param name="reportedDependencies">
    /// The files the compiler reported for each object (by object path) in the previous build.
    /// </param>
    /// <param name="projectRoot">The directory relative step outputs are resolved against.</param>
    public static void Add(
        ActionGraph graph,
        IReadOnlyList<BuildAction> preBuildActions,
        IReadOnlyDictionary<string, IReadOnlyList<string>> reportedDependencies,
        string projectRoot)
    {
        if (preBuildActions.Count == 0)
        {
            return;
        }

        var stepOutputs = preBuildActions.ToDictionary(
            step => step,
            step => step.Outputs.Select(output => Path.GetFullPath(output.Path, projectRoot)).ToList());
        var steps = preBuildActions.ToHashSet();

        foreach (var action in graph.Actions)
        {
            if (steps.Contains(action))
            {
                continue;
            }

            // Links, archives and custom actions do not list all their inputs in advance (a library a step
            // writes may not exist yet), so they keep a full dependency on every step that declares outputs.
            var isCompile = action.Type is ActionType.Compile or ActionType.GeneratePCH;
            HashSet<string>? consumed = null;
            foreach (var step in preBuildActions)
            {
                var outputs = stepOutputs[step];
                bool consumes;
                if (outputs.Count == 0)
                {
                    consumes = false;
                }
                else if (!isCompile)
                {
                    consumes = true;
                }
                else
                {
                    consumed ??= GetConsumedPaths(action, reportedDependencies, projectRoot);
                    consumes = outputs.Any(consumed.Contains);
                }

                if (consumes)
                {
                    action.Dependencies.Add(step);
                    step.Dependents.Add(action);
                }
                else
                {
                    graph.AddOrderOnlyDependency(action, step);
                }
            }
        }
    }

    /// <summary>
    /// The files a compile action reads: its inputs and the headers its compiler reported last time. A header a
    /// translation unit starts to include changes the source or another reported header, so the action is
    /// rebuilt anyway; without a report the action's state input already forces a rebuild.
    /// </summary>
    private static HashSet<string> GetConsumedPaths(
        BuildAction action,
        IReadOnlyDictionary<string, IReadOnlyList<string>> reportedDependencies,
        string projectRoot)
    {
        var consumed = new HashSet<string>(PathComparer);
        foreach (var input in action.Inputs)
        {
            consumed.Add(Path.GetFullPath(input.Path, projectRoot));
        }

        foreach (var output in action.Outputs)
        {
            if (reportedDependencies.TryGetValue(output.Path, out var dependencies))
            {
                consumed.UnionWith(dependencies.Select(path => Path.GetFullPath(path, projectRoot)));
            }
        }

        return consumed;
    }
}
