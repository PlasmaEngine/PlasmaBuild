// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Works out the include paths and preprocessor definitions a module is compiled with. The build and every
/// project generator use this, so IDE code models see what the compiler sees.
/// </summary>
/// <remarks>
/// A module compiles with its source directory, its <c>Public</c> and <c>Private</c> folders and its own include
/// paths, plus the source directory, <c>Public</c> folder and public include paths of every module it depends on,
/// directly or transitively. Its definitions are the build definitions (configuration, platform and
/// <see cref="BuildContext.GlobalDefinitions"/>), the target's global definitions, its own public and private
/// definitions and the public definitions of the modules it depends on.
/// </remarks>
public sealed class ModuleCompileEnvironment
{
    private readonly string _projectRoot;
    private readonly IReadOnlyDictionary<string, ModuleRules> _modules;

    /// <param name="projectRoot">Directory relative module source directories are resolved against.</param>
    /// <param name="modules">Modules dependencies are looked up in, by name.</param>
    public ModuleCompileEnvironment(string projectRoot, IReadOnlyDictionary<string, ModuleRules> modules)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        ArgumentNullException.ThrowIfNull(modules);
        _projectRoot = projectRoot;
        _modules = modules;
    }

    /// <param name="projectRoot">Directory relative module source directories are resolved against.</param>
    /// <param name="modules">Modules dependencies are looked up in. The first module of each name wins.</param>
    public ModuleCompileEnvironment(string projectRoot, IEnumerable<ModuleRules> modules)
        : this(projectRoot, CreateLookup(modules))
    {
    }

    /// <summary>
    /// Definition every module of a configuration is compiled with, such as <c>PLASMABUILD_DEVELOPMENT=1</c>.
    /// </summary>
    public static string GetConfigurationDefinition(BuildConfiguration configuration) =>
        $"PLASMABUILD_{configuration.ToString().ToUpperInvariant()}=1";

    /// <summary>
    /// Definition every module of a platform is compiled with, such as <c>PLASMABUILD_WINDOWS=1</c>.
    /// </summary>
    public static string GetPlatformDefinition(TargetPlatform platform) =>
        $"PLASMABUILD_{platform.ToString().ToUpperInvariant()}=1";

    /// <summary>
    /// Definitions that come from the build rather than the rules: configuration, platform and the context's
    /// global definitions.
    /// </summary>
    public static IReadOnlyList<string> GetBuildDefinitions(BuildContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return
        [
            GetConfigurationDefinition(context.Configuration),
            GetPlatformDefinition(context.Platform),
            .. context.GlobalDefinitions
        ];
    }

    /// <summary>
    /// Absolute source directory of a module.
    /// </summary>
    public string GetSourceDirectory(ModuleRules module) => GetSourceDirectory(module, _projectRoot);

    /// <summary>
    /// Absolute source directory of a module: its <see cref="ModuleRules.SourceDirectory"/>, or
    /// <c>Source/&lt;Name&gt;</c>, relative to <paramref name="projectRoot"/>.
    /// </summary>
    public static string GetSourceDirectory(ModuleRules module, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(module);
        return Path.Combine(projectRoot, module.SourceDirectory ?? $"Source/{module.Name}");
    }

    /// <summary>
    /// Include paths of <paramref name="module"/>, in the order the compiler searches them.
    /// </summary>
    public IReadOnlyList<string> GetIncludePaths(ModuleRules module)
    {
        ArgumentNullException.ThrowIfNull(module);

        var paths = new List<string>();
        var visited = new HashSet<string>();

        void AddPath(string path)
        {
            if (!paths.Contains(path))
            {
                paths.Add(path);
            }
        }

        void AddModule(ModuleRules current, bool includePrivate)
        {
            if (!visited.Add(current.Name))
            {
                return;
            }

            var sourceDirectory = GetSourceDirectory(current);
            AddPath(sourceDirectory);

            var publicDirectory = Path.Combine(sourceDirectory, "Public");
            if (Directory.Exists(publicDirectory))
            {
                AddPath(publicDirectory);
            }

            // Private folders and include paths belong to the module being compiled, never to its dependencies.
            if (includePrivate)
            {
                var privateDirectory = Path.Combine(sourceDirectory, "Private");
                if (Directory.Exists(privateDirectory))
                {
                    AddPath(privateDirectory);
                }
            }

            foreach (var includePath in current.PublicIncludePaths)
            {
                AddPath(ResolvePath(sourceDirectory, includePath));
            }

            if (includePrivate)
            {
                foreach (var includePath in current.PrivateIncludePaths)
                {
                    AddPath(ResolvePath(sourceDirectory, includePath));
                }
            }

            foreach (var dependencyName in current.PublicDependencies.Concat(current.PrivateDependencies))
            {
                if (_modules.TryGetValue(dependencyName, out var dependency))
                {
                    AddModule(dependency, includePrivate: false);
                }
            }
        }

        AddModule(module, includePrivate: true);
        return paths;
    }

    /// <summary>
    /// Definitions <paramref name="module"/> is compiled with in <paramref name="target"/> for
    /// <paramref name="context"/>, build definitions first.
    /// </summary>
    public IReadOnlyList<string> GetDefinitions(ModuleRules module, TargetRules target, BuildContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return GetBuildDefinitions(context)
            .Concat(GetRuleDefinitions(module, target))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Definitions that come from the rules: the target's global definitions, the module's own definitions and the
    /// public definitions of the modules it depends on. Generators that describe several configurations at once add
    /// the build definitions themselves.
    /// </summary>
    public IReadOnlyList<string> GetRuleDefinitions(ModuleRules module, TargetRules target)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(target);

        var definitions = new List<string>();
        definitions.AddRange(target.GlobalDefinitions);
        definitions.AddRange(module.PublicDefinitions);
        definitions.AddRange(module.PrivateDefinitions);

        var visited = new HashSet<string>();
        void AddDependencyDefinitions(ModuleRules current)
        {
            if (!visited.Add(current.Name))
            {
                return;
            }

            foreach (var dependencyName in current.PublicDependencies.Concat(current.PrivateDependencies))
            {
                if (_modules.TryGetValue(dependencyName, out var dependency))
                {
                    definitions.AddRange(dependency.PublicDefinitions);
                    AddDependencyDefinitions(dependency);
                }
            }
        }

        AddDependencyDefinitions(module);
        return definitions.Distinct(StringComparer.Ordinal).ToList();
    }

    private static string ResolvePath(string sourceDirectory, string path) =>
        Path.IsPathRooted(path) ? path : Path.Combine(sourceDirectory, path);

    private static Dictionary<string, ModuleRules> CreateLookup(IEnumerable<ModuleRules> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var lookup = new Dictionary<string, ModuleRules>();
        foreach (var module in modules)
        {
            lookup.TryAdd(module.Name, module);
        }

        return lookup;
    }
}
