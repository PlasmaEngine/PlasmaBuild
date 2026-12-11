// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

public sealed record WorkspaceModuleResolution(
    IReadOnlyList<TargetRules> Targets,
    IReadOnlyList<ModuleRules> Modules,
    IReadOnlyDictionary<string, IReadOnlyList<ModuleRules>> ModulesByTargetName);

/// <summary>
/// Resolves target and module closures for a workspace.
/// </summary>
public static class WorkspaceModuleResolver
{
    public static WorkspaceModuleResolution Resolve(
        WorkspaceRules workspace,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules)
    {
        if (workspace.TargetNames.Count == 0)
        {
            throw new InvalidOperationException(
                $"Workspace '{workspace.Name}' does not list any targets. Add target names to TargetNames.");
        }

        var selectedTargets = new List<TargetRules>();
        var targetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var targetName in workspace.TargetNames)
        {
            var target = allTargets.FirstOrDefault(t =>
                t.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
                $"{t.Name}Target".Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
                t.GetType().Name.Equals(targetName, StringComparison.OrdinalIgnoreCase));

            if (target == null)
            {
                throw new InvalidOperationException(
                    $"Workspace '{workspace.Name}' references unknown target '{targetName}'.");
            }

            AddVisibleTarget(target);
        }

        var unionModules = new List<ModuleRules>();
        var moduleNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var modulesByTargetName = new Dictionary<string, IReadOnlyList<ModuleRules>>(StringComparer.OrdinalIgnoreCase);

        foreach (var target in selectedTargets)
        {
            var targetBuildOrder = TargetDependencyResolver.ResolveBuildOrder(target, allTargets);
            var targetModuleList = new List<ModuleRules>();
            var targetModuleNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var buildTarget in targetBuildOrder)
            {
                var buildTargetModules = TargetModuleResolver.Resolve(buildTarget, allModules);
                foreach (var module in buildTargetModules)
                {
                    if (targetModuleNames.Add(module.Name))
                    {
                        targetModuleList.Add(module);
                    }
                }
            }

            modulesByTargetName[target.Name] = targetModuleList;

            foreach (var module in targetModuleList)
            {
                if (moduleNames.Add(module.Name))
                {
                    unionModules.Add(module);
                }
            }
        }

        return new WorkspaceModuleResolution(selectedTargets, unionModules, modulesByTargetName);

        void AddVisibleTarget(TargetRules target)
        {
            if (!targetNames.Add(target.Name))
            {
                return;
            }

            selectedTargets.Add(target);

            foreach (var runtimeTargetName in target.RuntimeTargets.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var runtimeTarget = allTargets.FirstOrDefault(t =>
                    t.Name.Equals(runtimeTargetName, StringComparison.OrdinalIgnoreCase) ||
                    $"{t.Name}Target".Equals(runtimeTargetName, StringComparison.OrdinalIgnoreCase) ||
                    t.GetType().Name.Equals(runtimeTargetName, StringComparison.OrdinalIgnoreCase));

                if (runtimeTarget == null)
                {
                    throw new InvalidOperationException(
                        $"Target '{target.Name}' references unknown runtime target '{runtimeTargetName}'.");
                }

                AddVisibleTarget(runtimeTarget);
            }
        }
    }
}
