// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Platforms;

/// <summary>
/// Platform extension folders: files under <c>Platforms/&lt;Name&gt;/</c>, where the name is a
/// platform or platform group, belong to that platform only.
/// </summary>
/// <remarks>
/// This lets platform-specific rules and source code (including NDA console code) live in
/// folders that can be stored and distributed separately, for example as a git submodule.
/// </remarks>
public static class PlatformFolders
{
    /// <summary>
    /// Name of the directory that holds per-platform folders.
    /// </summary>
    public const string FolderName = "Platforms";

    private static readonly char[] Separators = ['/', '\\'];

    /// <summary>
    /// Gets the platform or group names of every <c>Platforms/&lt;Name&gt;/</c> folder in a relative path.
    /// </summary>
    public static IReadOnlyList<string> GetPlatformFolderNames(string relativePath)
    {
        var segments = relativePath.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        var names = new List<string>();

        // The last segment is the file name, so a platform folder needs at least one segment after it.
        for (var i = 0; i < segments.Length - 2; i++)
        {
            if (string.Equals(segments[i], FolderName, StringComparison.OrdinalIgnoreCase))
            {
                names.Add(segments[i + 1]);
            }
        }

        return names;
    }

    /// <summary>
    /// Whether a source file should be compiled for <paramref name="platform"/>. Files outside platform
    /// folders are always compiled; files inside are compiled only when every platform folder names the
    /// platform or one of its groups.
    /// </summary>
    /// <param name="relativePath">Path relative to the module source directory.</param>
    /// <param name="platform">Platform being built.</param>
    public static bool IsIncludedForPlatform(string relativePath, TargetPlatform platform) =>
        GetPlatformFolderNames(relativePath).All(name => PlatformRegistry.IsInGroup(platform, name));

    /// <summary>
    /// Whether a rule file should be compiled. Rule files inside platform folders are compiled only when
    /// the folder names a registered platform or group, so rules for a console are skipped when its
    /// plugin is not installed.
    /// </summary>
    /// <param name="relativePath">Path relative to the project root.</param>
    public static bool IsRuleFileAvailable(string relativePath) =>
        GetPlatformFolderNames(relativePath).All(PlatformRegistry.IsKnownPlatformOrGroup);
}
