// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Platforms.Android;
using PlasmaBuild.Platforms.WebAssembly;

namespace PlasmaBuild.Platforms;

/// <summary>
/// Packaging and deployment support shipped with PlasmaBuild for built-in platforms. Each provider has the same
/// shape as a platform plugin's (<see cref="IPlatformPackagingProvider"/>, <see cref="IPlatformDeploymentProvider"/>),
/// so the same code could ship as a plugin.
/// </summary>
public static class BuiltInPlatformExtensions
{
    private static readonly Lazy<IReadOnlyList<object>> ProvidersValue = new(CreateProviders);

    /// <summary>
    /// Built-in providers.
    /// </summary>
    public static IReadOnlyList<object> Providers => ProvidersValue.Value;

    /// <summary>
    /// Packagers of the built-in providers.
    /// </summary>
    public static IReadOnlyList<IPlatformPackager> Packagers =>
        Providers.OfType<IPlatformPackagingProvider>().SelectMany(provider => provider.CreatePackagers()).ToList();

    /// <summary>
    /// Deployers of the built-in providers.
    /// </summary>
    public static IReadOnlyList<IPlatformDeployer> Deployers =>
        Providers.OfType<IPlatformDeploymentProvider>().SelectMany(provider => provider.CreateDeployers()).ToList();

    private static IReadOnlyList<object> CreateProviders() => [new AndroidPlatformExtension(), new WebAssemblyPlatformExtension()];
}
