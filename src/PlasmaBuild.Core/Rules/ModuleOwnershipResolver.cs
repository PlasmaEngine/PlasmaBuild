// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Determines which modules a target must compile itself versus which are already
/// provided (and exported) by a dependent shared/static library target.
/// <para>
/// PlasmaBuild shared libraries auto-export every symbol they compile (mirroring the
/// CMake <c>WINDOWS_EXPORT_ALL_SYMBOLS</c> behaviour), so a dependency library DLL
/// exports its entire compiled module closure — including any third-party static
/// libraries folded into it. Consequently every module (engine or third-party) must
/// be compiled into exactly one library target; folding the same module into two
/// libraries would make both export it and produce duplicate-symbol link errors in
/// any consumer that links both import libraries.
/// </para>
/// <para>
/// The compile set is therefore the target's full module closure minus the union of
/// the full module closures of all transitive library-target dependencies. Each
/// module is owned by exactly one library, and consumers import the entire closure
/// (engine and third-party alike) through the dependency import libraries.
/// </para>
/// </summary>
public static class ModuleOwnershipResolver
{
    /// <summary>
    /// The result of resolving a target's compile set and its import-library dependencies.
    /// </summary>
    /// <param name="CompileModules">
    /// Modules whose object files must be compiled into this target, in dependency order.
    /// </param>
    /// <param name="ReferencedModules">
    /// The full module closure of the target (compiled plus imported). Used for include
    /// path and preprocessor definition resolution so imported modules still resolve to
    /// <c>dllimport</c> usage requirements.
    /// </param>
    /// <param name="ImportTargets">
    /// Library targets whose import libraries must be linked into this target.
    /// </param>
    public sealed record Plan(
        IReadOnlyList<ModuleRules> CompileModules,
        IReadOnlyList<ModuleRules> ReferencedModules,
        IReadOnlyList<TargetRules> ImportTargets)
    {
        /// <summary>
        /// Library targets a monolithic target compiles into itself instead of building them. Their runtime files
        /// are staged with it.
        /// </summary>
        public IReadOnlyList<TargetRules> AbsorbedTargets { get; init; } = [];
    }

    /// <summary>
    /// Resolves the compile set and import-library dependencies for the given target.
    /// </summary>
    public static Plan Resolve(
        TargetRules target,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules)
    {
        var referenced = TargetModuleResolver.Resolve(target, allModules);

        var hostExecutable = FindHostExecutable(target, allTargets);
        if (hostExecutable != null)
        {
            return ResolveHosted(referenced, hostExecutable, allTargets, allModules);
        }

        var importTargets = CollectTransitiveLibraryDependencies(target, allTargets);

        if (target.IsMonolithic)
        {
            return ResolveMonolithic(referenced, importTargets, allModules);
        }

        // Every transitive library-target dependency owns (and auto-exports) its full
        // module closure. The union of those closures is the import boundary: anything
        // already compiled by a dependency library is linked through its import library
        // instead of being recompiled here. Because the transitive library set is closed,
        // every shared module ends up owned by exactly one library target.
        var importBoundary = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var importTarget in importTargets)
        {
            foreach (var ownedModule in TargetModuleResolver.Resolve(importTarget, allModules))
            {
                // Only modules whose symbols are exported by the owning DLL can be imported
                // across a DLL boundary. Non-exported modules (third-party static libraries
                // without an export macro, or external import-library modules such as Qt)
                // must be compiled or linked by every consumer, so keep them out of the
                // import boundary.
                if (!ownedModule.ExportsSymbols)
                {
                    continue;
                }

                importBoundary.Add(ownedModule.Name);
            }
        }

        // Preserve dependency order from the full closure for deterministic linking.
        var compileModules = referenced
            .Where(module => !importBoundary.Contains(module.Name))
            .ToList();

        return new Plan(compileModules, referenced, importTargets);
    }

    /// <summary>
    /// A monolithic target owns every module of its library dependencies and imports nothing. Their object
    /// files go to the linker directly (not through archives), so self-registering code such as reflection or
    /// plugin registration is never dropped by archive member selection.
    /// </summary>
    private static Plan ResolveMonolithic(
        IReadOnlyList<ModuleRules> referenced,
        IReadOnlyList<TargetRules> libraryTargets,
        IReadOnlyList<ModuleRules> allModules)
    {
        var modules = new List<ModuleRules>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Deepest libraries first, so the closure stays in dependency order.
        foreach (var libraryTarget in libraryTargets.Reverse())
        {
            foreach (var module in TargetModuleResolver.Resolve(libraryTarget, allModules))
            {
                if (seen.Add(module.Name))
                {
                    modules.Add(module);
                }
            }
        }

        foreach (var module in referenced)
        {
            if (seen.Add(module.Name))
            {
                modules.Add(module);
            }
        }

        return new Plan(modules, modules, []) { AbsorbedTargets = libraryTargets };
    }

    /// <summary>
    /// The monolithic executable named by <see cref="TargetRules.HostExecutable"/>, or null when the target has none or
    /// the executable isn't monolithic in this build.
    /// </summary>
    public static TargetRules? FindHostExecutable(TargetRules target, IReadOnlyList<TargetRules> allTargets)
    {
        if (string.IsNullOrEmpty(target.HostExecutable))
        {
            return null;
        }

        var host = FindTarget(allTargets, target.HostExecutable);
        if (host == null)
        {
            throw new InvalidOperationException(
                $"Target '{target.Name}' names unknown host executable '{target.HostExecutable}'.");
        }

        return host is { Type: TargetType.Executable, IsMonolithic: true } ? host : null;
    }

    /// <summary>
    /// A library loaded by a monolithic executable imports every exported module the executable compiles, through the
    /// executable's import library, and compiles the rest of its closure (its own modules and non-exported ones) itself.
    /// </summary>
    private static Plan ResolveHosted(
        IReadOnlyList<ModuleRules> referenced,
        TargetRules hostExecutable,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules)
    {
        var hostPlan = Resolve(hostExecutable, allTargets, allModules);

        var importBoundary = new HashSet<string>(
            hostPlan.CompileModules.Where(module => module.ExportsSymbols).Select(module => module.Name),
            StringComparer.OrdinalIgnoreCase);

        var compileModules = referenced
            .Where(module => !importBoundary.Contains(module.Name))
            .ToList();

        return new Plan(compileModules, referenced, [hostExecutable]);
    }

    /// <summary>
    /// Collects the transitive set of library (shared or static) targets reachable through
    /// the target's <see cref="TargetRules.TargetDependencies"/> and enabled
    /// <see cref="TargetRules.OptionalTargetDependencies"/>.
    /// </summary>
    private static IReadOnlyList<TargetRules> CollectTransitiveLibraryDependencies(
        TargetRules target,
        IReadOnlyList<TargetRules> allTargets)
    {
        var result = new List<TargetRules>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<TargetRules>();
        queue.Enqueue(target);
        visited.Add(target.Name);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            foreach (var dependencyName in EnumerateDependencyNames(current))
            {
                var dependency = FindTarget(allTargets, dependencyName);
                if (dependency is not { Enabled: true })
                {
                    continue;
                }

                if (!visited.Add(dependency.Name))
                {
                    continue;
                }

                queue.Enqueue(dependency);

                if (IsLibraryTarget(dependency))
                {
                    result.Add(dependency);
                }
            }
        }

        return result;
    }

    private static IEnumerable<string> EnumerateDependencyNames(TargetRules target)
    {
        return target.TargetDependencies.Concat(target.OptionalTargetDependencies);
    }

    private static bool IsLibraryTarget(TargetRules target)
    {
        return target.Type is TargetType.SharedLibrary or TargetType.StaticLibrary;
    }

    private static TargetRules? FindTarget(IReadOnlyList<TargetRules> allTargets, string targetName)
    {
        return allTargets.FirstOrDefault(t =>
            t.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
            $"{t.Name}Target".Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
            t.GetType().Name.Equals(targetName, StringComparison.OrdinalIgnoreCase));
    }
}
