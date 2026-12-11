// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Toolchains;

/// <summary>
/// What each build configuration means for the command builders.
/// </summary>
public static class ConfigurationFlags
{
    /// <summary>
    /// Whether the configuration is a release build: <c>NDEBUG</c> is defined (so <c>assert</c> compiles away) and
    /// the link is never incremental. Development keeps its asserts.
    /// </summary>
    public static bool IsRelease(BuildConfiguration configuration) =>
        configuration is BuildConfiguration.Release or BuildConfiguration.Shipping;

    /// <summary>
    /// Whether the configuration is optimised. Only Debug is not.
    /// </summary>
    public static bool IsOptimized(BuildConfiguration configuration) =>
        configuration != BuildConfiguration.Debug;

    /// <summary>
    /// Definitions every source of the configuration is compiled with.
    /// </summary>
    public static IReadOnlyList<string> GetDefinitions(BuildConfiguration configuration) =>
        IsRelease(configuration) ? ["NDEBUG"] : [];
}
