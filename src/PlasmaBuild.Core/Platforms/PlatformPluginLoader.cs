// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Reflection;
using System.Runtime.Loader;

namespace PlasmaBuild.Core.Platforms;

/// <summary>
/// Discovers and loads platform plugins from plugin folders.
/// </summary>
public static class PlatformPluginLoader
{
    /// <summary>
    /// Environment variable holding extra plugin search directories, separated by the path separator.
    /// </summary>
    public const string SearchPathEnvironmentVariable = "PLASMABUILD_PLATFORM_PATH";

    private static readonly object Sync = new();
    private static readonly HashSet<string> ScannedDirectories = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<PlatformPluginLoadContext> LoadContexts = [];

    static PlatformPluginLoader()
    {
        // Compiled rule assemblies live in the default context but may reference plugin types
        // (for example from Platforms/<Id>/ rule files), so resolve those from the plugin contexts.
        AssemblyLoadContext.Default.Resolving += ResolveFromPlugins;
    }

    /// <summary>
    /// Name of the folder inside a project's <c>Platforms/&lt;Name&gt;/</c> folder that holds a plugin
    /// shipped with the project.
    /// </summary>
    public const string ProjectPluginFolderName = "PlasmaBuild";

    /// <summary>
    /// Plugin search directories in priority order. The first plugin found for an id wins.
    /// </summary>
    /// <param name="projectRoot">
    /// Project root whose <c>.plasmabuild/platforms</c> folder and <c>Platforms/*/PlasmaBuild</c> plugin
    /// folders are searched, if any.
    /// </param>
    /// <remarks>
    /// Order: <see cref="SearchPathEnvironmentVariable"/>, the project's <c>.plasmabuild/platforms</c>, plugins
    /// shipped in the project's platform folders, the user's <c>~/.plasmabuild/platforms</c>, and the
    /// <c>PlatformPlugins</c> folder next to PlasmaBuild.
    /// </remarks>
    public static IReadOnlyList<string> GetDefaultSearchPaths(string? projectRoot)
    {
        var paths = new List<string>();

        var environmentPaths = Environment.GetEnvironmentVariable(SearchPathEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(environmentPaths))
        {
            paths.AddRange(environmentPaths
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        if (!string.IsNullOrEmpty(projectRoot))
        {
            paths.Add(Path.Combine(projectRoot, ".plasmabuild", "platforms"));
            paths.AddRange(GetProjectPlatformPluginDirectories(projectRoot));
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            paths.Add(Path.Combine(userProfile, ".plasmabuild", "platforms"));
        }

        paths.Add(Path.Combine(AppContext.BaseDirectory, "PlatformPlugins"));

        return paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Plugin folders shipped with a project: every existing <c>Platforms/&lt;Name&gt;/PlasmaBuild</c> folder
    /// under the project root, ordered by platform folder name. This lets a platform folder kept in its own
    /// repository (for example a submodule) carry the plugin that builds it.
    /// </summary>
    public static IReadOnlyList<string> GetProjectPlatformPluginDirectories(string projectRoot)
    {
        var platformsDirectory = Path.Combine(projectRoot, PlatformFolders.FolderName);
        if (!Directory.Exists(platformsDirectory))
        {
            return [];
        }

        return Directory.EnumerateDirectories(platformsDirectory)
            .Select(platformDirectory => Path.Combine(platformDirectory, ProjectPluginFolderName))
            .Where(Directory.Exists)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Loads plugins from the default search paths. Directories that were already scanned are skipped,
    /// so this is safe to call more than once.
    /// </summary>
    public static PlatformPluginLoadResult LoadDefault(string? projectRoot) =>
        LoadFrom(GetDefaultSearchPaths(projectRoot));

    /// <summary>
    /// Loads every plugin found in the given directories. Each directory may itself be a plugin folder
    /// or contain plugin folders one level down.
    /// </summary>
    public static PlatformPluginLoadResult LoadFrom(IEnumerable<string> searchDirectories)
    {
        var result = new PlatformPluginLoadResult();

        lock (Sync)
        {
            foreach (var directory in searchDirectories)
            {
                var fullDirectory = Path.GetFullPath(directory);
                if (!Directory.Exists(fullDirectory) || !ScannedDirectories.Add(fullDirectory))
                {
                    continue;
                }

                foreach (var manifestPath in FindManifests(fullDirectory))
                {
                    LoadPlugin(manifestPath, result);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Forgets which directories were scanned. Intended for tests.
    /// </summary>
    internal static void ResetForTesting()
    {
        lock (Sync)
        {
            ScannedDirectories.Clear();
        }
    }

    private static IEnumerable<string> FindManifests(string directory)
    {
        var ownManifest = Path.Combine(directory, PlatformPluginManifest.FileName);
        if (File.Exists(ownManifest))
        {
            return [ownManifest];
        }

        return Directory.EnumerateDirectories(directory)
            .Select(child => Path.Combine(child, PlatformPluginManifest.FileName))
            .Where(File.Exists)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void LoadPlugin(string manifestPath, PlatformPluginLoadResult result)
    {
        PlatformPluginManifest manifest;
        try
        {
            manifest = PlatformPluginManifest.Load(manifestPath);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            result.Errors.Add(new PlatformPluginLoadError(manifestPath, null, exception.Message));
            return;
        }

        if (PlatformRegistry.Plugins.Any(plugin =>
                string.Equals(plugin.Manifest.Id, manifest.Id, StringComparison.OrdinalIgnoreCase)))
        {
            // A higher-priority search path already provided this plugin.
            result.Skipped.Add(manifestPath);
            return;
        }

        if (!PlatformPluginApi.IsCompatible(manifest.ApiVersion))
        {
            result.Errors.Add(new PlatformPluginLoadError(
                manifestPath,
                manifest.Id,
                $"Plugin targets platform plugin API {manifest.PluginApiVersion}, but this PlasmaBuild provides " +
                $"{PlatformPluginApi.Version.ToString(2)}. Update the plugin or PlasmaBuild."));
            return;
        }

        var pluginDirectory = Path.GetDirectoryName(manifestPath)!;
        var entryAssemblyPath = Path.GetFullPath(Path.Combine(pluginDirectory, manifest.EntryAssembly));
        if (!File.Exists(entryAssemblyPath))
        {
            result.Errors.Add(new PlatformPluginLoadError(
                manifestPath,
                manifest.Id,
                $"Entry assembly '{manifest.EntryAssembly}' was not found."));
            return;
        }

        try
        {
            var loadContext = new PlatformPluginLoadContext(manifest.Id, entryAssemblyPath);
            var assembly = loadContext.LoadFromAssemblyPath(entryAssemblyPath);
            LoadContexts.Add(loadContext);
            var instances = CreatePluginInstances(assembly);
            if (instances.Count == 0)
            {
                result.Errors.Add(new PlatformPluginLoadError(
                    manifestPath,
                    manifest.Id,
                    $"'{manifest.EntryAssembly}' contains no public {nameof(IPlatformPlugin)} implementation."));
                return;
            }

            var descriptors = instances.SelectMany(instance => instance.GetPlatforms()).ToList();
            var sdks = instances.SelectMany(instance => instance.CreateSDKs()).ToList();
            var plugin = new LoadedPlatformPlugin
            {
                Manifest = manifest,
                Directory = pluginDirectory,
                Assembly = assembly,
                Instances = instances,
                SDKs = sdks,
                Deployers = instances.OfType<IPlatformDeploymentProvider>()
                    .SelectMany(provider => provider.CreateDeployers())
                    .ToList(),
                Packagers = instances.OfType<IPlatformPackagingProvider>()
                    .SelectMany(provider => provider.CreatePackagers())
                    .ToList()
            };

            PlatformRegistry.RegisterPlugin(plugin, descriptors);
            result.Loaded.Add(plugin);
        }
        catch (Exception exception)
        {
            var cause = exception is TargetInvocationException { InnerException: not null } invocation
                ? invocation.InnerException!
                : exception;
            result.Errors.Add(new PlatformPluginLoadError(manifestPath, manifest.Id, cause.Message));
        }
    }

    private static Assembly? ResolveFromPlugins(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        PlatformPluginLoadContext[] contexts;
        lock (Sync)
        {
            contexts = LoadContexts.ToArray();
        }

        foreach (var loadContext in contexts)
        {
            var assembly = loadContext.Assemblies.FirstOrDefault(candidate =>
                string.Equals(candidate.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase));
            if (assembly != null)
            {
                return assembly;
            }
        }

        return null;
    }

    private static List<IPlatformPlugin> CreatePluginInstances(Assembly assembly)
    {
        return assembly.GetExportedTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IPlatformPlugin).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type => (IPlatformPlugin)Activator.CreateInstance(type)!)
            .ToList();
    }
}

/// <summary>
/// Outcome of a plugin load pass.
/// </summary>
public sealed class PlatformPluginLoadResult
{
    public List<LoadedPlatformPlugin> Loaded { get; } = [];
    public List<PlatformPluginLoadError> Errors { get; } = [];

    /// <summary>
    /// Manifests ignored because a plugin with the same id was already loaded.
    /// </summary>
    public List<string> Skipped { get; } = [];
}

/// <summary>
/// A plugin that could not be loaded.
/// </summary>
public sealed record PlatformPluginLoadError(string ManifestPath, string? PluginId, string Message);

/// <summary>
/// Isolates a plugin's private dependencies while sharing PlasmaBuild assemblies with the host,
/// so plugin types implement the host's interfaces.
/// </summary>
internal sealed class PlatformPluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;
    private readonly string _pluginDirectory;

    public PlatformPluginLoadContext(string pluginId, string entryAssemblyPath)
        : base($"PlatformPlugin:{pluginId}")
    {
        _resolver = new AssemblyDependencyResolver(entryAssemblyPath);
        _pluginDirectory = Path.GetDirectoryName(entryAssemblyPath)!;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name == null || IsHostAssembly(assemblyName.Name))
        {
            return null;
        }

        var path = _resolver.ResolveAssemblyToPath(assemblyName) ??
            ProbePluginDirectory(assemblyName.Name);
        return path != null ? LoadFromAssemblyPath(path) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path != null ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
    }

    private static bool IsHostAssembly(string name) =>
        name.StartsWith("PlasmaBuild.", StringComparison.OrdinalIgnoreCase) &&
        !name.StartsWith("PlasmaBuild.Platform.", StringComparison.OrdinalIgnoreCase);

    private string? ProbePluginDirectory(string name)
    {
        var candidate = Path.Combine(_pluginDirectory, name + ".dll");
        return File.Exists(candidate) ? candidate : null;
    }
}
