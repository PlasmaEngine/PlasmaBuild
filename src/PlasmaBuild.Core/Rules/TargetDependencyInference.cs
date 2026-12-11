// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Adds target dependencies that follow from module dependencies, so rule files don't have to keep
/// <see cref="TargetRules.TargetDependencies"/> in step with the modules by hand.
/// </summary>
/// <remarks>
/// A library target (shared or static) builds the modules it names in <see cref="TargetRules.ExtraModules"/> and
/// <see cref="TargetRules.LaunchModuleName"/>. For every target that has <see cref="TargetRules.InferTargetDependencies"/>
/// set, the module dependencies (public, private and runtime) of the modules it builds are followed; reaching a module
/// that exactly one other enabled library target builds for the platform adds that target. The walk does not continue
/// through that module: its own dependencies are the library target's concern. Targets already named as target,
/// optional or runtime-target dependencies are not added again.
/// </remarks>
public static class TargetDependencyInference
{
    /// <summary>
    /// Adds the inferred dependencies to every target in <paramref name="targets"/>.
    /// </summary>
    public static void Apply(IReadOnlyList<TargetRules> targets, IReadOnlyList<ModuleRules> modules)
    {
        var modulesByName = new Dictionary<string, ModuleRules>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modules)
        {
            modulesByName.TryAdd(module.Name, module);
        }

        var producersByModule = new Dictionary<string, List<TargetRules>>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in targets.Where(IsProducer))
        {
            foreach (var moduleName in GetBuiltModules(target).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!producersByModule.TryGetValue(moduleName, out var producers))
                {
                    producersByModule[moduleName] = producers = [];
                }

                producers.Add(target);
            }
        }

        foreach (var target in targets)
        {
            if (target is { InferTargetDependencies: true, Enabled: true })
            {
                InferDependencies(target, targets, modulesByName, producersByModule);
            }
        }
    }

    private static void InferDependencies(
        TargetRules target,
        IReadOnlyList<TargetRules> targets,
        Dictionary<string, ModuleRules> modulesByName,
        Dictionary<string, List<TargetRules>> producersByModule)
    {
        var ownModules = new HashSet<string>(
            GetBuiltModules(target).Concat(target.RuntimeDependencies),
            StringComparer.OrdinalIgnoreCase);
        var listed = new HashSet<TargetRules>(
            target.TargetDependencies
                .Concat(target.OptionalTargetDependencies)
                .Concat(target.RuntimeTargets)
                .Select(name => FindTarget(targets, name))
                .OfType<TargetRules>());

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        foreach (var moduleName in ownModules)
        {
            if (visited.Add(moduleName))
            {
                queue.Enqueue(moduleName);
            }
        }

        while (queue.Count > 0)
        {
            if (!modulesByName.TryGetValue(queue.Dequeue(), out var module))
            {
                // Unknown modules are reported by the module resolvers.
                continue;
            }

            foreach (var dependencyName in module.PublicDependencies
                         .Concat(module.PrivateDependencies)
                         .Concat(module.RuntimeDependencies))
            {
                if (!visited.Add(dependencyName))
                {
                    continue;
                }

                if (!ownModules.Contains(dependencyName) &&
                    producersByModule.TryGetValue(dependencyName, out var producers) &&
                    producers.Count == 1 &&
                    producers[0] != target)
                {
                    var producer = producers[0];
                    if (listed.Add(producer))
                    {
                        target.AddInferredTargetDependency(new InferredTargetDependency(producer.Name, module.Name, dependencyName));
                    }

                    continue;
                }

                queue.Enqueue(dependencyName);
            }
        }
    }

    /// <summary>
    /// Whether a target is one that others can depend on for its modules: an enabled library target that supports
    /// the platform being built.
    /// </summary>
    private static bool IsProducer(TargetRules target) =>
        target is { Enabled: true, Type: TargetType.SharedLibrary or TargetType.StaticLibrary } &&
        target.SupportedPlatforms.Contains(target.Platform);

    private static IEnumerable<string> GetBuiltModules(TargetRules target) =>
        string.IsNullOrEmpty(target.LaunchModuleName)
            ? target.ExtraModules
            : target.ExtraModules.Append(target.LaunchModuleName);

    private static TargetRules? FindTarget(IReadOnlyList<TargetRules> targets, string name) =>
        targets.FirstOrDefault(t =>
            t.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
            $"{t.Name}Target".Equals(name, StringComparison.OrdinalIgnoreCase) ||
            t.GetType().Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
