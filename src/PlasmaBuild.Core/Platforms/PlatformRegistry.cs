// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Reflection;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Packaging;

namespace PlasmaBuild.Core.Platforms;

/// <summary>
/// Process-wide registry of known platforms and loaded platform plugins.
/// </summary>
public static class PlatformRegistry
{
    private static readonly object Sync = new();
    private static readonly Dictionary<string, PlatformDescriptor> Descriptors = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<LoadedPlatformPlugin> LoadedPlugins = [];

    static PlatformRegistry()
    {
        RegisterBuiltInPlatforms();
    }

    /// <summary>
    /// All registered platforms, built-in first, then in registration order.
    /// </summary>
    public static IReadOnlyList<PlatformDescriptor> Platforms
    {
        get
        {
            lock (Sync)
            {
                return Descriptors.Values.ToList();
            }
        }
    }

    /// <summary>
    /// Loaded platform plugins.
    /// </summary>
    public static IReadOnlyList<LoadedPlatformPlugin> Plugins
    {
        get
        {
            lock (Sync)
            {
                return LoadedPlugins.ToList();
            }
        }
    }

    /// <summary>
    /// Assemblies of loaded plugins, used as references when compiling rule files.
    /// </summary>
    public static IReadOnlyList<Assembly> PluginAssemblies => Plugins.Select(plugin => plugin.Assembly).ToList();

    /// <summary>
    /// SDKs contributed by loaded plugins.
    /// </summary>
    public static IReadOnlyList<IPlatformSDK> PluginSDKs => Plugins.SelectMany(plugin => plugin.SDKs).ToList();

    /// <summary>
    /// The loaded plugin that registered a platform, or null for built-in or unknown platforms.
    /// </summary>
    public static LoadedPlatformPlugin? GetPlugin(TargetPlatform platform)
    {
        var pluginId = Get(platform)?.PluginId;
        return pluginId == null
            ? null
            : Plugins.FirstOrDefault(plugin => string.Equals(plugin.Manifest.Id, pluginId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The deployer for a platform, or null if its plugin does not provide one.
    /// </summary>
    public static IPlatformDeployer? GetDeployer(TargetPlatform platform) =>
        GetPlugin(platform)?.Deployers.FirstOrDefault(deployer => deployer.Platform == platform);

    /// <summary>
    /// Packagers that loaded plugins provide for a platform, in plugin load order. A plugin may package a
    /// platform it does not register, such as a built-in one.
    /// </summary>
    public static IReadOnlyList<IPlatformPackager> GetPackagers(TargetPlatform platform) =>
        Plugins.SelectMany(plugin => plugin.Packagers).Where(packager => packager.Platform == platform).ToList();

    /// <summary>
    /// Looks up a registered platform by name (case-insensitive).
    /// </summary>
    public static bool TryGet(string name, out PlatformDescriptor descriptor)
    {
        lock (Sync)
        {
            return Descriptors.TryGetValue(name, out descriptor!);
        }
    }

    /// <summary>
    /// Gets the descriptor for a platform, or null if it is not registered.
    /// </summary>
    public static PlatformDescriptor? Get(TargetPlatform platform) =>
        TryGet(platform.Name, out var descriptor) ? descriptor : null;

    /// <summary>
    /// Whether a platform belongs to a group. A platform is always considered part of a group
    /// with its own name.
    /// </summary>
    public static bool IsInGroup(TargetPlatform platform, string group)
    {
        if (string.Equals(platform.Name, group, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Get(platform)?.IsInGroup(group) ?? false;
    }

    /// <summary>
    /// Whether a name is a registered platform or a group of a registered platform.
    /// </summary>
    public static bool IsKnownPlatformOrGroup(string name)
    {
        lock (Sync)
        {
            return Descriptors.ContainsKey(name) ||
                Descriptors.Values.Any(descriptor => descriptor.IsInGroup(name));
        }
    }

    /// <summary>
    /// Registers a platform.
    /// </summary>
    /// <exception cref="InvalidOperationException">The platform is already registered.</exception>
    public static void Register(PlatformDescriptor descriptor)
    {
        lock (Sync)
        {
            RegisterLocked(descriptor);
        }
    }

    internal static void RegisterPlugin(LoadedPlatformPlugin plugin, IReadOnlyList<PlatformDescriptor> descriptors)
    {
        lock (Sync)
        {
            foreach (var descriptor in descriptors)
            {
                if (Descriptors.TryGetValue(descriptor.Platform.Name, out var existing))
                {
                    var owner = existing.PluginId ?? "PlasmaBuild";
                    throw new InvalidOperationException(
                        $"Platform '{descriptor.Platform}' from plugin '{plugin.Manifest.Id}' is already registered by '{owner}'.");
                }
            }

            foreach (var descriptor in descriptors)
            {
                descriptor.PluginId = plugin.Manifest.Id;
                RegisterLocked(descriptor);
            }

            LoadedPlugins.Add(plugin);
        }
    }

    /// <summary>
    /// Removes plugin platforms and restores the built-in set. Intended for tests.
    /// </summary>
    internal static void ResetForTesting()
    {
        lock (Sync)
        {
            Descriptors.Clear();
            LoadedPlugins.Clear();
            RegisterBuiltInPlatforms();
        }
    }

    private static void RegisterLocked(PlatformDescriptor descriptor)
    {
        if (descriptor.Platform == TargetPlatform.Unknown)
        {
            throw new InvalidOperationException("The Unknown platform cannot be registered.");
        }

        if (!Descriptors.TryAdd(descriptor.Platform.Name, descriptor))
        {
            throw new InvalidOperationException($"Platform '{descriptor.Platform}' is already registered.");
        }
    }

    private static void RegisterBuiltInPlatforms()
    {
        RegisterLocked(new PlatformDescriptor
        {
            Platform = TargetPlatform.Windows,
            DefaultArchitecture = TargetArchitecture.X64,
            SupportedArchitectures = [TargetArchitecture.X64, TargetArchitecture.X86, TargetArchitecture.ARM64],
            Groups = ["Desktop", "Microsoft"]
        });
        RegisterLocked(new PlatformDescriptor
        {
            Platform = TargetPlatform.Linux,
            DefaultArchitecture = TargetArchitecture.X64,
            SupportedArchitectures = [TargetArchitecture.X64, TargetArchitecture.X86, TargetArchitecture.ARM64, TargetArchitecture.ARMv7],
            Groups = ["Desktop", "Unix"]
        });
        RegisterLocked(new PlatformDescriptor
        {
            Platform = TargetPlatform.FreeBSD,
            DefaultArchitecture = TargetArchitecture.X64,
            SupportedArchitectures = [TargetArchitecture.X64, TargetArchitecture.X86, TargetArchitecture.ARM64, TargetArchitecture.ARMv7],
            Groups = ["Desktop", "Unix"]
        });
        RegisterLocked(new PlatformDescriptor
        {
            Platform = TargetPlatform.Android,
            DefaultArchitecture = TargetArchitecture.ARM64,
            SupportedArchitectures = [TargetArchitecture.ARM64, TargetArchitecture.ARMv7, TargetArchitecture.X64, TargetArchitecture.X86],
            Groups = ["Mobile", "Unix"]
        });
        RegisterLocked(new PlatformDescriptor
        {
            Platform = TargetPlatform.iOS,
            DefaultArchitecture = TargetArchitecture.ARM64,
            SupportedArchitectures = [TargetArchitecture.ARM64, TargetArchitecture.X64],
            Groups = ["Mobile", "Apple"]
        });
        RegisterLocked(new PlatformDescriptor
        {
            Platform = TargetPlatform.Mac,
            DefaultArchitecture = TargetArchitecture.ARM64,
            SupportedArchitectures = [TargetArchitecture.ARM64, TargetArchitecture.X64],
            Groups = ["Desktop", "Apple", "Unix"],
            ExecutableExtension = "",
            SharedLibraryExtension = ".dylib",
            StaticLibraryExtension = ".a"
        });
        RegisterLocked(new PlatformDescriptor
        {
            Platform = TargetPlatform.WebAssembly,
            DisplayName = "WebAssembly",
            DefaultArchitecture = TargetArchitecture.Wasm32,
            SupportedArchitectures = [TargetArchitecture.Wasm32],
            Groups = ["WebAssembly"],
            DefaultLinkType = LinkType.Monolithic,
            SupportsSharedLibraries = false,
            ExecutableExtension = ".js",
            StaticLibraryExtension = ".a"
        });
    }
}

/// <summary>
/// A platform plugin that has been loaded into the process.
/// </summary>
public sealed class LoadedPlatformPlugin
{
    public required PlatformPluginManifest Manifest { get; init; }
    public required string Directory { get; init; }
    public required Assembly Assembly { get; init; }
    public required IReadOnlyList<IPlatformPlugin> Instances { get; init; }
    public required IReadOnlyList<IPlatformSDK> SDKs { get; init; }

    /// <summary>
    /// Deployers from plugin instances implementing <see cref="IPlatformDeploymentProvider"/>.
    /// </summary>
    public IReadOnlyList<IPlatformDeployer> Deployers { get; init; } = [];

    /// <summary>
    /// Packagers from plugin instances implementing <see cref="IPlatformPackagingProvider"/>.
    /// </summary>
    public IReadOnlyList<IPlatformPackager> Packagers { get; init; } = [];

    /// <summary>
    /// Identity used to invalidate caches when a plugin is added, removed or updated.
    /// </summary>
    public string Identity => $"{Manifest.Id}@{Manifest.Version}#{Assembly.ManifestModule.ModuleVersionId:D}";
}
