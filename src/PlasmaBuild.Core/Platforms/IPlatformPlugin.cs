// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Platforms;

/// <summary>
/// Entry point implemented by a platform plugin assembly.
/// </summary>
/// <remarks>
/// Platform plugins are distributed separately from PlasmaBuild (for example NDA console
/// support). A plugin is a folder containing a <c>plasmabuild-platform.json</c> manifest and
/// the assemblies it names. The host creates one instance of every public, non-abstract type
/// implementing this interface in the entry assembly.
/// </remarks>
public interface IPlatformPlugin
{
    /// <summary>
    /// Platforms provided by the plugin.
    /// </summary>
    IEnumerable<PlatformDescriptor> GetPlatforms();

    /// <summary>
    /// SDKs (and through them toolchains) provided by the plugin.
    /// </summary>
    IEnumerable<IPlatformSDK> CreateSDKs();
}

/// <summary>
/// Version of the platform plugin API exposed by this build of PlasmaBuild.
/// </summary>
/// <remarks>
/// <para>
/// The API is the public surface of <c>PlasmaBuild.Core</c> and <c>PlasmaBuild.Platforms</c>, shipped to plugin
/// authors as the <c>PlasmaBuild.Sdk</c> package. A plugin declares the version of the SDK it was built against
/// in its manifest's <c>pluginApiVersion</c>, and PlasmaBuild loads it when <see cref="IsCompatible"/> holds:
/// </para>
/// <list type="bullet">
/// <item>The <b>minor</b> version goes up when the API only grows (new types, members or optional interfaces).
/// Older plugins keep loading; a plugin built against the new minor version is refused by older PlasmaBuild
/// releases, which lack what it may call.</item>
/// <item>The <b>major</b> version goes up when a change breaks existing plugins (a member is removed or its
/// signature or meaning changes). Plugins for another major version are refused.</item>
/// </list>
/// <para>
/// Keep <c>PlasmaBuildPluginApiVersion</c> in <c>src/PlasmaBuild.Sdk/build/PlasmaBuild.Sdk.props</c> equal to
/// <see cref="Version"/>; the SDK checks plugin manifests against it at build time.
/// </para>
/// </remarks>
public static class PlatformPluginApi
{
    /// <summary>
    /// Plugins must target the same major version and a minor version no newer than this.
    /// </summary>
    public static Version Version { get; } = new(1, 0);

    /// <summary>
    /// Whether a plugin built against <paramref name="pluginApiVersion"/> can be loaded.
    /// </summary>
    public static bool IsCompatible(Version pluginApiVersion) =>
        pluginApiVersion.Major == Version.Major && pluginApiVersion.Minor <= Version.Minor;
}
