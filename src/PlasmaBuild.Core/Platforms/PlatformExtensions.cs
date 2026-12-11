// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Platforms;

/// <summary>
/// Optional interface for an <see cref="IPlatformPlugin"/> that applies default settings to every target
/// built for its platforms, for example packaging steps every console executable needs.
/// </summary>
/// <remarks>
/// Defaults run after the target's constructor and before rule extensions, so extensions can adjust them.
/// Targets opt out by setting <see cref="TargetRules.UsePlatformDefaults"/> to false.
/// </remarks>
public interface IPlatformTargetDefaults
{
    /// <summary>
    /// Applies defaults to a target created for <paramref name="context"/>.
    /// </summary>
    void ConfigureTarget(TargetRules target, BuildContext context);
}

/// <summary>
/// Optional interface for an <see cref="IPlatformPlugin"/> that can deploy and run builds on devices.
/// </summary>
public interface IPlatformDeploymentProvider
{
    /// <summary>
    /// Deployers for the plugin's platforms.
    /// </summary>
    IEnumerable<IPlatformDeployer> CreateDeployers();
}

/// <summary>
/// Optional interface for an <see cref="IPlatformPlugin"/> that packages targets built for its platforms.
/// </summary>
public interface IPlatformPackagingProvider
{
    /// <summary>
    /// Packagers for the plugin's platforms.
    /// </summary>
    IEnumerable<IPlatformPackager> CreatePackagers();
}

/// <summary>
/// Deploys and runs a built target on a device (for example a console devkit).
/// </summary>
public interface IPlatformDeployer
{
    /// <summary>
    /// Platform this deployer handles.
    /// </summary>
    TargetPlatform Platform { get; }

    /// <summary>
    /// Copies or registers the build on the device. Returns a process-style exit code.
    /// </summary>
    Task<int> DeployAsync(PlatformDeployRequest request, CancellationToken ct = default);

    /// <summary>
    /// Deploys if needed, launches the build and waits for it to exit, streaming its output.
    /// Returns the application's exit code when available.
    /// </summary>
    Task<int> RunAsync(PlatformDeployRequest request, CancellationToken ct = default);
}

/// <summary>
/// What to deploy or run.
/// </summary>
public sealed class PlatformDeployRequest
{
    /// <summary>
    /// Target, created for <see cref="Context"/>.
    /// </summary>
    public required TargetRules Target { get; init; }

    public required BuildContext Context { get; init; }

    /// <summary>
    /// Device name or address; null uses the platform's default device.
    /// </summary>
    public string? Device { get; init; }

    /// <summary>
    /// Arguments passed to the application when running.
    /// </summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>
    /// Receives progress and application output lines.
    /// </summary>
    public Action<string> Output { get; init; } = Console.WriteLine;

    /// <summary>
    /// Receives error lines.
    /// </summary>
    public Action<string> Error { get; init; } = Console.Error.WriteLine;

    /// <summary>
    /// Folder <c>deploy --output</c> names, for platforms that deploy by copying the build to a folder; null when
    /// none was given.
    /// </summary>
    public string? DestinationDirectory { get; init; }

    /// <summary>
    /// Output directory of the target for this context.
    /// </summary>
    public string OutputDirectory => Target.OutputDirectory ?? Context.OutputDirectory;

    /// <summary>
    /// Output name of the target.
    /// </summary>
    public string OutputName => Target.OutputName ?? Target.Name;
}
