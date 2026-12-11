// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Platforms;

/// <summary>
/// Checks whether a platform can build a target at all, before any of it is compiled.
/// </summary>
public static class PlatformTargetSupport
{
    /// <summary>
    /// Diagnostic code for a target the platform cannot build, such as a shared library on WebAssembly.
    /// </summary>
    public const string UnsupportedTargetCode = "PB1014";

    /// <summary>
    /// Why <paramref name="platform"/> cannot build <paramref name="target"/>, or null when it can.
    /// </summary>
    public static string? GetUnsupportedReason(TargetPlatform platform, TargetRules target)
    {
        var descriptor = PlatformRegistry.Get(platform);
        if (descriptor == null || descriptor.SupportsSharedLibraries) return null;

        var name = descriptor.GetDisplayName();
        if (target.Type == TargetType.SharedLibrary)
        {
            return $"Target '{target.Name}' is a shared library, which {name} cannot build: {name} links everything into one program. " +
                "Make it a static library, or exclude it from this platform.";
        }

        return target.LinkType == LinkType.Modular
            ? $"Target '{target.Name}' asks for a modular link, which {name} cannot build: {name} links everything into one program. Remove LinkType = Modular for this platform."
            : null;
    }
}
