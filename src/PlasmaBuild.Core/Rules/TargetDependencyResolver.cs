// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Resolves target-level build dependencies without making those targets
/// workspace-visible or module/link dependencies.
/// </summary>
public static class TargetDependencyResolver
{
    public static IReadOnlyList<TargetRules> ResolveBuildOrder(
        TargetRules target,
        IReadOnlyList<TargetRules> allTargets)
    {
        var result = new List<TargetRules>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();

        void Visit(TargetRules current)
        {
            if (!current.Enabled)
            {
                var reason = string.IsNullOrWhiteSpace(current.DisabledReason)
                    ? string.Empty
                    : $" {current.DisabledReason}";
                throw new InvalidOperationException($"Target '{current.Name}' is disabled.{reason}");
            }

            if (visited.Contains(current.Name))
            {
                return;
            }

            if (!visiting.Add(current.Name))
            {
                var cycle = stack.Reverse().Concat([current.Name]).ToList();
                throw new InvalidOperationException(TargetDependencyCycle.Describe(cycle, allTargets));
            }

            stack.Push(current.Name);

            // A monolithic target compiles its library dependencies' modules itself, so those libraries are not built.
            // A library hosted by a monolithic executable imports them from that executable instead, which is built first.
            var hostExecutable = ModuleOwnershipResolver.FindHostExecutable(current, allTargets);
            if (hostExecutable != null)
            {
                Visit(hostExecutable);
            }

            var compilesLibraries = current.IsMonolithic || hostExecutable != null;

            foreach (var dependencyName in current.TargetDependencies.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var dependency = FindTarget(allTargets, dependencyName);
                if (dependency == null)
                {
                    throw new InvalidOperationException(
                        $"Target '{current.Name}' references unknown target dependency '{dependencyName}'.");
                }

                if (compilesLibraries && IsLibrary(dependency))
                {
                    continue;
                }

                Visit(dependency);
            }

            foreach (var dependencyName in current.OptionalTargetDependencies.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var dependency = FindTarget(allTargets, dependencyName);
                if (dependency is not { Enabled: true } || (compilesLibraries && IsLibrary(dependency)))
                {
                    continue;
                }

                Visit(dependency);
            }

            foreach (var runtimeTargetName in current.RuntimeTargets.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var runtimeTarget = FindTarget(allTargets, runtimeTargetName);
                if (runtimeTarget == null)
                {
                    throw new InvalidOperationException(
                        $"Target '{current.Name}' references unknown runtime target '{runtimeTargetName}'.");
                }

                // A monolithic binary loads no libraries at runtime.
                if (!runtimeTarget.SupportedPlatforms.Contains(current.Platform) || (compilesLibraries && IsLibrary(runtimeTarget)))
                {
                    continue;
                }

                Visit(runtimeTarget);
            }

            stack.Pop();
            visiting.Remove(current.Name);
            visited.Add(current.Name);
            result.Add(current);
        }

        Visit(target);
        return result;
    }

    private static bool IsLibrary(TargetRules target) =>
        target.Type is TargetType.SharedLibrary or TargetType.StaticLibrary;

    private static TargetRules? FindTarget(IReadOnlyList<TargetRules> allTargets, string targetName)
    {
        return allTargets.FirstOrDefault(t =>
            t.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
            $"{t.Name}Target".Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
            t.GetType().Name.Equals(targetName, StringComparison.OrdinalIgnoreCase));
    }
}
