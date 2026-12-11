// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Platforms.WebAssembly;

/// <summary>
/// WebAssembly deployment, shipped with PlasmaBuild but shaped like a platform plugin's extension.
/// </summary>
public sealed class WebAssemblyPlatformExtension : IPlatformDeploymentProvider
{
    /// <inheritdoc />
    public IEnumerable<IPlatformDeployer> CreateDeployers()
    {
        yield return new WebAssemblyDeployer();
    }
}
