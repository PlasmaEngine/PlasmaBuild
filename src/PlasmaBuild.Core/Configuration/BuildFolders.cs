// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Configuration;

/// <summary>
/// Names the per-build folders under <c>Binaries</c> and <c>Intermediate</c>. A platform's default architecture
/// uses <c>&lt;Platform&gt;_&lt;Configuration&gt;</c> (for example <c>Windows_Development</c>); any other architecture
/// adds its name (for example <c>Windows_ARM64_Development</c>), so builds for two architectures never overwrite
/// each other's binaries and objects. Everything that builds, deploys, launches or generates projects for these
/// folders uses this class so the paths stay the same everywhere.
/// </summary>
public static class BuildFolders
{
    /// <summary>
    /// The folder name for a platform, architecture and configuration.
    /// </summary>
    public static string GetFolderName(TargetPlatform platform, TargetArchitecture architecture, BuildConfiguration configuration)
    {
        return GetFolderName(platform, architecture, configuration.ToString());
    }

    /// <summary>
    /// The folder name for a platform, architecture and configuration name.
    /// </summary>
    public static string GetFolderName(TargetPlatform platform, TargetArchitecture architecture, string configuration)
    {
        return IsDefaultArchitecture(platform, architecture)
            ? $"{platform}_{configuration}"
            : $"{platform}_{architecture}_{configuration}";
    }

    /// <summary>
    /// Whether <paramref name="architecture"/> is the platform's default (or unspecified), which keeps the folder
    /// name without an architecture.
    /// </summary>
    public static bool IsDefaultArchitecture(TargetPlatform platform, TargetArchitecture architecture)
    {
        return architecture == TargetArchitecture.Unknown ||
            architecture == (PlatformRegistry.Get(platform)?.DefaultArchitecture ?? TargetArchitecture.X64);
    }
}
