// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// How one target came to depend on another.
/// </summary>
public enum TargetLinkKind
{
    /// <summary>Named in <see cref="TargetRules.TargetDependencies"/>.</summary>
    Listed,

    /// <summary>Added by <see cref="TargetDependencyInference"/> because a module depends on a module the target builds.</summary>
    Inferred,

    /// <summary>Named in <see cref="TargetRules.OptionalTargetDependencies"/>; used only when that target exists and is enabled.</summary>
    Optional,

    /// <summary>Named in <see cref="TargetRules.RuntimeTargets"/>; built alongside and loaded at run time.</summary>
    Runtime,

    /// <summary>The monolithic executable named by <see cref="TargetRules.HostExecutable"/>.</summary>
    Host
}

/// <summary>
/// A dependency of one target on another, with the reason it exists.
/// </summary>
/// <param name="Target">The canonical name of the target depended on, or the name as written when no target matches.</param>
/// <param name="Kind">Why the dependency exists.</param>
/// <param name="Resolved">Whether a target with that name exists (and, for optional dependencies, is enabled).</param>
/// <param name="DependentModule">For an inferred link, the module of the dependent target that needs <paramref name="Module"/>.</param>
/// <param name="Module">For an inferred link, the module the depended-on target builds.</param>
public sealed record TargetLink(string Target, TargetLinkKind Kind, bool Resolved, string? DependentModule = null, string? Module = null);

/// <summary>
/// Modules a target links from a library target instead of compiling them.
/// </summary>
public sealed record ImportedModuleSet(string Target, IReadOnlyList<string> Modules);

/// <summary>
/// The resolved build graph of one target.
/// </summary>
/// <param name="Links">Every target dependency, in the order the rule declares them.</param>
/// <param name="BuildOrder">The targets that are built to build this one, dependencies first, ending with this target.</param>
/// <param name="ModuleClosure">Every module the target uses, dependencies first.</param>
/// <param name="CompiledModules">The modules compiled into this target's binary, dependencies first.</param>
/// <param name="ImportedModules">The modules linked from library targets, grouped by the library that compiles them.</param>
/// <param name="AbsorbedTargets">Library targets a monolithic target compiles into itself instead of building.</param>
/// <param name="Error">Why the graph could not be resolved, or null. The lists hold what was resolved before the failure.</param>
public sealed record TargetGraph(
    IReadOnlyList<TargetLink> Links,
    IReadOnlyList<string> BuildOrder,
    IReadOnlyList<string> ModuleClosure,
    IReadOnlyList<string> CompiledModules,
    IReadOnlyList<ImportedModuleSet> ImportedModules,
    IReadOnlyList<string> AbsorbedTargets,
    string? Error);

/// <summary>
/// The resolved targets of one workspace.
/// </summary>
/// <param name="Targets">Targets shown in IDE projects: the listed targets and their runtime targets.</param>
/// <param name="BuildTargets">Every target built for the workspace: the build orders of <paramref name="Targets"/> combined.</param>
/// <param name="Error">Why the workspace could not be resolved, or null.</param>
public sealed record WorkspaceGraph(IReadOnlyList<string> Targets, IReadOnlyList<string> BuildTargets, string? Error);

/// <summary>
/// Where one module is used.
/// </summary>
/// <param name="Dependents">Modules that name this module as a public, private or runtime dependency.</param>
/// <param name="UsedByTargets">Targets whose module closure contains this module.</param>
/// <param name="CompiledInto">Targets that compile this module into their binary.</param>
public sealed record ModuleGraph(IReadOnlyList<string> Dependents, IReadOnlyList<string> UsedByTargets, IReadOnlyList<string> CompiledInto);

/// <summary>
/// The resolved build graph of a whole project, keyed by canonical rule names.
/// </summary>
/// <param name="Targets">The graph of each target, by target name.</param>
/// <param name="Workspaces">The graph of each workspace, by workspace name.</param>
/// <param name="Modules">Where each module is used, by module name.</param>
/// <param name="UnusedTargets">Targets no workspace builds.</param>
/// <param name="UnusedModules">Modules no target uses.</param>
public sealed record ProjectGraph(
    IReadOnlyDictionary<string, TargetGraph> Targets,
    IReadOnlyDictionary<string, WorkspaceGraph> Workspaces,
    IReadOnlyDictionary<string, ModuleGraph> Modules,
    IReadOnlyList<string> UnusedTargets,
    IReadOnlyList<string> UnusedModules);

/// <summary>
/// Resolves the build graph of every target, workspace and module the way a build resolves it, so tools can show it
/// without repeating the resolution rules. A rule that cannot be resolved reports its error and leaves the others intact.
/// </summary>
public static class ProjectGraphResolver
{
    public static ProjectGraph Resolve(
        IReadOnlyList<WorkspaceRules> workspaces,
        IReadOnlyList<TargetRules> targets,
        IReadOnlyList<ModuleRules> modules)
    {
        var targetGraphs = new Dictionary<string, TargetGraph>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in targets)
        {
            targetGraphs[target.Name] = ResolveTarget(target, targets, modules);
        }

        var workspaceGraphs = new Dictionary<string, WorkspaceGraph>(StringComparer.OrdinalIgnoreCase);
        foreach (var workspace in workspaces)
        {
            workspaceGraphs[workspace.Name] = ResolveWorkspace(workspace, targets, modules);
        }

        var moduleGraphs = new Dictionary<string, ModuleGraph>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modules)
        {
            var dependents = modules
                .Where(other => DirectDependencies(other).Contains(module.Name, StringComparer.OrdinalIgnoreCase))
                .Select(other => other.Name)
                .ToList();
            var usedBy = targets
                .Where(target => targetGraphs[target.Name].ModuleClosure.Contains(module.Name, StringComparer.OrdinalIgnoreCase))
                .Select(target => target.Name)
                .ToList();
            var compiledInto = targets
                .Where(target => targetGraphs[target.Name].CompiledModules.Contains(module.Name, StringComparer.OrdinalIgnoreCase))
                .Select(target => target.Name)
                .ToList();
            moduleGraphs[module.Name] = new ModuleGraph(dependents, usedBy, compiledInto);
        }

        var builtByWorkspaces = new HashSet<string>(
            workspaceGraphs.Values.SelectMany(graph => graph.BuildTargets),
            StringComparer.OrdinalIgnoreCase);
        var unusedTargets = targets
            .Where(target => !builtByWorkspaces.Contains(target.Name))
            .Select(target => target.Name)
            .ToList();
        var unusedModules = modules
            .Where(module => moduleGraphs[module.Name].UsedByTargets.Count == 0)
            .Select(module => module.Name)
            .ToList();

        return new ProjectGraph(targetGraphs, workspaceGraphs, moduleGraphs, unusedTargets, unusedModules);
    }

    private static TargetGraph ResolveTarget(
        TargetRules target,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules)
    {
        var links = ResolveLinks(target, allTargets);
        IReadOnlyList<string> buildOrder = [];
        IReadOnlyList<string> closure = [];
        IReadOnlyList<string> compiled = [];
        IReadOnlyList<ImportedModuleSet> imported = [];
        IReadOnlyList<string> absorbed = [];

        try
        {
            buildOrder = Names(TargetDependencyResolver.ResolveBuildOrder(target, allTargets));
            closure = Names(TargetModuleResolver.Resolve(target, allModules));

            var plan = ModuleOwnershipResolver.Resolve(target, allTargets, allModules);
            compiled = Names(plan.CompileModules);
            absorbed = Names(plan.AbsorbedTargets);

            var compiledSet = new HashSet<string>(compiled, StringComparer.OrdinalIgnoreCase);
            var importSets = new List<ImportedModuleSet>();
            foreach (var importTarget in plan.ImportTargets)
            {
                var provided = new HashSet<string>(
                    Names(ModuleOwnershipResolver.Resolve(importTarget, allTargets, allModules).CompileModules),
                    StringComparer.OrdinalIgnoreCase);
                var fromTarget = closure
                    .Where(name => !compiledSet.Contains(name) && provided.Contains(name))
                    .ToList();
                if (fromTarget.Count > 0)
                {
                    importSets.Add(new ImportedModuleSet(importTarget.Name, fromTarget));
                }
            }

            imported = importSets;
            return new TargetGraph(links, buildOrder, closure, compiled, imported, absorbed, null);
        }
        catch (InvalidOperationException exception)
        {
            return new TargetGraph(links, buildOrder, closure, compiled, imported, absorbed, exception.Message);
        }
    }

    private static List<TargetLink> ResolveLinks(TargetRules target, IReadOnlyList<TargetRules> allTargets)
    {
        var links = new List<TargetLink>();
        var inferred = target.InferredTargetDependencies;

        foreach (var name in target.TargetDependencies.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dependency = FindTarget(allTargets, name);
            var canonical = dependency?.Name ?? name;
            var reasons = inferred.Where(item => item.TargetName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (reasons.Count == 0)
            {
                links.Add(new TargetLink(canonical, TargetLinkKind.Listed, dependency != null));
                continue;
            }

            foreach (var reason in reasons)
            {
                links.Add(new TargetLink(canonical, TargetLinkKind.Inferred, dependency != null, reason.DependentModule, reason.Module));
            }
        }

        foreach (var name in target.OptionalTargetDependencies.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dependency = FindTarget(allTargets, name);
            links.Add(new TargetLink(dependency?.Name ?? name, TargetLinkKind.Optional, dependency is { Enabled: true }));
        }

        foreach (var name in target.RuntimeTargets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dependency = FindTarget(allTargets, name);
            links.Add(new TargetLink(dependency?.Name ?? name, TargetLinkKind.Runtime, dependency != null));
        }

        if (!string.IsNullOrEmpty(target.HostExecutable))
        {
            var host = FindTarget(allTargets, target.HostExecutable);
            links.Add(new TargetLink(host?.Name ?? target.HostExecutable, TargetLinkKind.Host, host != null));
        }

        return links;
    }

    private static WorkspaceGraph ResolveWorkspace(
        WorkspaceRules workspace,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules)
    {
        try
        {
            var resolution = WorkspaceModuleResolver.Resolve(workspace, allTargets, allModules);
            var visible = Names(resolution.Targets);
            var buildTargets = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in resolution.Targets)
            {
                foreach (var name in Names(TargetDependencyResolver.ResolveBuildOrder(target, allTargets)))
                {
                    if (seen.Add(name))
                    {
                        buildTargets.Add(name);
                    }
                }
            }

            return new WorkspaceGraph(visible, buildTargets, null);
        }
        catch (InvalidOperationException exception)
        {
            return new WorkspaceGraph([], [], exception.Message);
        }
    }

    private static IEnumerable<string> DirectDependencies(ModuleRules module) =>
        module.PublicDependencies.Concat(module.PrivateDependencies).Concat(module.RuntimeDependencies);

    private static IReadOnlyList<string> Names(IEnumerable<TargetRules> targets) => targets.Select(target => target.Name).ToList();

    private static IReadOnlyList<string> Names(IEnumerable<ModuleRules> modules) => modules.Select(module => module.Name).ToList();

    private static TargetRules? FindTarget(IReadOnlyList<TargetRules> allTargets, string targetName)
    {
        return allTargets.FirstOrDefault(t =>
            t.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
            $"{t.Name}Target".Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
            t.GetType().Name.Equals(targetName, StringComparison.OrdinalIgnoreCase));
    }
}
