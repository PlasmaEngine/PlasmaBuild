// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Runtime.InteropServices;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI;

/// <summary>
/// Parses platform and architecture command-line values against the platform registry.
/// </summary>
internal static class PlatformArguments
{
    /// <summary>
    /// Parses a platform name. An empty value selects the host platform.
    /// </summary>
    public static bool TryParsePlatform(string? value, out TargetPlatform platform, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            platform = PlatformFactory.GetHostPlatform();
            if (platform == TargetPlatform.Unknown)
            {
                platform = TargetPlatform.Windows;
            }

            return true;
        }

        if (TargetPlatform.TryParse(value, out platform))
        {
            return true;
        }

        error = DescribeUnknownPlatform(value);
        return false;
    }

    /// <summary>
    /// Parses an architecture. An empty value selects the host architecture when building for the
    /// host platform, and the platform's default architecture otherwise.
    /// </summary>
    public static bool TryParseArchitecture(
        string? value,
        TargetPlatform platform,
        out TargetArchitecture architecture,
        out string error)
    {
        error = string.Empty;
        var descriptor = PlatformRegistry.Get(platform);

        if (string.IsNullOrWhiteSpace(value))
        {
            architecture = platform == PlatformFactory.GetHostPlatform()
                ? GetHostArchitecture()
                : descriptor?.DefaultArchitecture ?? TargetArchitecture.X64;
            return true;
        }

        if (!Enum.TryParse(value, ignoreCase: true, out architecture) ||
            architecture == TargetArchitecture.Unknown ||
            int.TryParse(value, out _))
        {
            error = $"Invalid architecture '{value}'. Valid values: {string.Join(", ", GetArchitectureNames())}.";
            return false;
        }

        if (descriptor != null && !descriptor.SupportedArchitectures.Contains(architecture))
        {
            error = $"Platform '{platform}' does not support architecture '{architecture}'. " +
                $"Supported: {string.Join(", ", descriptor.SupportedArchitectures)}.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Parses a build configuration name, ignoring case. Unknown names and numbers are errors that list the valid names.
    /// </summary>
    public static bool TryParseConfiguration(string? value, out BuildConfiguration configuration, out string error)
    {
        error = string.Empty;
        // Only names: Enum.TryParse would also accept numbers and comma-separated combinations.
        var name = Enum.GetNames<BuildConfiguration>()
            .FirstOrDefault(candidate => candidate.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (name != null)
        {
            configuration = Enum.Parse<BuildConfiguration>(name);
            return true;
        }

        configuration = BuildConfiguration.Development;
        error = $"Invalid configuration '{value}'. Valid values: {string.Join(", ", Enum.GetNames<BuildConfiguration>())}.";
        return false;
    }

    /// <summary>
    /// Names of all registered platforms.
    /// </summary>
    public static IEnumerable<string> GetPlatformNames() =>
        PlatformRegistry.Platforms.Select(descriptor => descriptor.Platform.Name);

    /// <summary>
    /// Error text for a platform that is not registered.
    /// </summary>
    public static string DescribeUnknownPlatform(string value)
    {
        var known = string.Join(", ", GetPlatformNames());
        if (!TargetPlatform.IsValidName(value.Trim()))
        {
            return $"Invalid platform '{value}'. Available platforms: {known}.";
        }

        return $"Unknown platform '{value}'. Available platforms: {known}. " +
            "If it is provided by a platform plugin, install the plugin and run 'plasmabuild platforms list'.";
    }

    private static IEnumerable<string> GetArchitectureNames() =>
        Enum.GetNames<TargetArchitecture>().Where(name => name != nameof(TargetArchitecture.Unknown));

    private static TargetArchitecture GetHostArchitecture() => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => TargetArchitecture.X64,
        Architecture.X86 => TargetArchitecture.X86,
        Architecture.Arm64 => TargetArchitecture.ARM64,
        _ => TargetArchitecture.X64
    };
}
