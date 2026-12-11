using System;
using System.Collections.Generic;
using System.Linq;

namespace PlasmaBuild.VisualStudio;

internal static class ProjectConfigurationSelectionRules
{
    internal static (string Configuration, string Platform) Select(
        string activeConfiguration,
        string activePlatform,
        string solutionConfiguration,
        string solutionPlatform,
        IReadOnlyList<(string Configuration, string Platform)> declaredConfigurations)
    {
        var active = declaredConfigurations.FirstOrDefault(configuration =>
            Equals(configuration.Configuration, activeConfiguration) &&
            Equals(configuration.Platform, activePlatform));
        if (!string.IsNullOrWhiteSpace(active.Configuration))
        {
            return active;
        }

        var separator = solutionConfiguration.LastIndexOf('-');
        var mappedConfiguration = separator >= 0
            ? solutionConfiguration.Substring(separator + 1)
            : solutionConfiguration;
        var candidates = declaredConfigurations
            .Where(configuration => Equals(configuration.Configuration, mappedConfiguration))
            .ToList();
        if (candidates.Count == 0)
        {
            return (activeConfiguration, activePlatform);
        }

        var solutionPlatformMatch = candidates.FirstOrDefault(configuration =>
            Equals(configuration.Platform, solutionPlatform));
        if (!string.IsNullOrWhiteSpace(solutionPlatformMatch.Configuration))
        {
            return solutionPlatformMatch;
        }

        var platformSeparator = solutionPlatform.LastIndexOf('-');
        var architecture = platformSeparator >= 0
            ? solutionPlatform.Substring(platformSeparator + 1)
            : solutionPlatform;
        var architectureMatch = candidates.FirstOrDefault(configuration =>
            Equals(configuration.Platform, architecture));
        if (!string.IsNullOrWhiteSpace(architectureMatch.Configuration))
        {
            return architectureMatch;
        }

        return candidates.Count == 1
            ? candidates[0]
            : (activeConfiguration, activePlatform);
    }

    private static bool Equals(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
