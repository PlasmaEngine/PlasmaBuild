// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Generators;

/// <summary>
/// Names of the binaries targets build, for generators that point an IDE at them.
/// </summary>
public static class TargetOutputFiles
{
    /// <summary>
    /// Extension of a target's binary on a platform: the one the platform descriptor declares, or the platform's
    /// usual one when it declares none.
    /// </summary>
    public static string GetExtension(TargetType type, TargetPlatform platform)
    {
        var descriptor = PlatformRegistry.Get(platform);
        var declared = type switch
        {
            TargetType.Executable => descriptor?.ExecutableExtension,
            TargetType.SharedLibrary => descriptor?.SharedLibraryExtension,
            TargetType.StaticLibrary => descriptor?.StaticLibraryExtension,
            _ => string.Empty
        };

        if (declared != null)
        {
            return declared;
        }

        var windows = platform == TargetPlatform.Windows;
        return type switch
        {
            TargetType.Executable => windows ? ".exe" : string.Empty,
            TargetType.SharedLibrary => windows ? ".dll" : PlatformRegistry.IsInGroup(platform, "Apple") ? ".dylib" : ".so",
            TargetType.StaticLibrary => windows ? ".lib" : ".a",
            _ => string.Empty
        };
    }

    /// <summary>
    /// File name of a target's binary on a platform: its output name and the platform's extension.
    /// </summary>
    public static string GetFileName(TargetRules target, TargetPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(target);
        return (target.OutputName ?? target.Name) + GetExtension(target.Type, platform);
    }
}
