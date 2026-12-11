// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// Android packaging and deployment, shipped with PlasmaBuild but shaped like a platform plugin's extensions.
/// </summary>
public sealed class AndroidPlatformExtension : IPlatformPackagingProvider, IPlatformDeploymentProvider
{
    /// <inheritdoc />
    public IEnumerable<IPlatformPackager> CreatePackagers()
    {
        yield return new AndroidPackager();
    }

    /// <inheritdoc />
    public IEnumerable<IPlatformDeployer> CreateDeployers()
    {
        yield return new AndroidDeployer();
    }
}
