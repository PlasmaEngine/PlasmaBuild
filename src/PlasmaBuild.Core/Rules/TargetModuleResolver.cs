// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Resolves the module closure for a target: ExtraModules seeds plus transitive
/// public and private dependencies.
/// </summary>
public static class TargetModuleResolver
{
    /// <summary>
    /// Returns modules referenced by the target in dependency order (dependencies first).
    /// </summary>
    public static IReadOnlyList<ModuleRules> Resolve(
        TargetRules target,
        IReadOnlyList<ModuleRules> allModules)
    {
        var moduleDict = allModules.ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);

        var seeds = new List<string>();
        seeds.AddRange(target.ExtraModules);
        if (!string.IsNullOrEmpty(target.LaunchModuleName))
        {
            seeds.Add(target.LaunchModuleName);
        }

        if (seeds.Count == 0)
        {
            throw new InvalidOperationException(
                $"Target '{target.Name}' has no modules. Add modules to ExtraModules or set LaunchModuleName.");
        }

        var unknownSeeds = seeds
            .Where(s => !moduleDict.ContainsKey(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (unknownSeeds.Count > 0)
        {
            throw new InvalidOperationException(
                $"Target '{target.Name}' references unknown module(s): {string.Join(", ", unknownSeeds)}");
        }

        var unknownRuntimeDependencies = target.RuntimeDependencies
            .Where(s => !moduleDict.ContainsKey(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (unknownRuntimeDependencies.Count > 0)
        {
            throw new InvalidOperationException(
                $"Target '{target.Name}' references unknown runtime module(s): {string.Join(", ", unknownRuntimeDependencies)}");
        }

        var closure = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();

        foreach (var seed in seeds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (closure.Add(seed))
            {
                queue.Enqueue(seed);
            }
        }

        foreach (var runtimeDependency in target.RuntimeDependencies.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (closure.Add(runtimeDependency))
            {
                queue.Enqueue(runtimeDependency);
            }
        }

        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            var module = moduleDict[name];
            ThrowIfDisabled(module);

            foreach (var dep in GetBuildAndRuntimeDependencies(module))
            {
                if (!moduleDict.TryGetValue(dep, out _))
                {
                    throw new InvalidOperationException(
                        $"Module '{module.Name}' depends on unknown module '{dep}'.");
                }

                if (closure.Add(dep))
                {
                    queue.Enqueue(dep);
                }
            }
        }

        return TopologicalSort(closure, moduleDict);
    }

    private static IReadOnlyList<ModuleRules> TopologicalSort(
        HashSet<string> closure,
        Dictionary<string, ModuleRules> moduleDict)
    {
        var result = new List<ModuleRules>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Visit(string name)
        {
            if (visited.Contains(name))
                return;
            if (visiting.Contains(name))
                throw new InvalidOperationException($"Circular module dependency detected: {name}");

            visiting.Add(name);
            var module = moduleDict[name];
            ThrowIfDisabled(module);

            foreach (var dep in GetBuildAndRuntimeDependencies(module))
            {
                if (closure.Contains(dep))
                {
                    Visit(dep);
                }
            }

            visiting.Remove(name);
            visited.Add(name);
            result.Add(module);
        }

        foreach (var name in closure)
        {
            Visit(name);
        }

        return result;
    }

    private static IEnumerable<string> GetBuildAndRuntimeDependencies(ModuleRules module)
    {
        return module.PublicDependencies
            .Concat(module.PrivateDependencies)
            .Concat(module.RuntimeDependencies);
    }

    private static void ThrowIfDisabled(ModuleRules module)
    {
        if (module.Enabled)
        {
            return;
        }

        var reason = string.IsNullOrWhiteSpace(module.DisabledReason)
            ? string.Empty
            : $" {module.DisabledReason}";
        throw new InvalidOperationException($"Module '{module.Name}' is disabled.{reason}");
    }
}
