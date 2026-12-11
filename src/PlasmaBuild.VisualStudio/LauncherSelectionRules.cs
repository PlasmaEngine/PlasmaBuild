using System;
using System.Text.RegularExpressions;

namespace PlasmaBuild.VisualStudio;

internal static class LauncherSelectionRules
{
    private static readonly Regex LegacyProjectName = new(
        @"^(?<target>.+)_(?<platform>Windows-(?:x64|ARM64)|Android-ARM64)_(?<role>Build|Deploy)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static bool Matches(
        string solutionConfiguration,
        string activeSolutionPlatform,
        string target,
        string launcherSolutionPlatform)
    {
        return !string.IsNullOrWhiteSpace(target) &&
            solutionConfiguration.StartsWith(target + "-", StringComparison.OrdinalIgnoreCase) &&
            activeSolutionPlatform.Equals(launcherSolutionPlatform, StringComparison.OrdinalIgnoreCase);
    }

    internal static int ParseIntegrationMajor(string version)
    {
        return int.TryParse(version.Split('.')[0], out var major)
            ? major
            : int.MaxValue;
    }

    internal static bool TryParseLegacyProjectName(
        string projectName,
        out string target,
        out string solutionPlatform,
        out string role)
    {
        var match = LegacyProjectName.Match(projectName);
        if (!match.Success)
        {
            target = string.Empty;
            solutionPlatform = string.Empty;
            role = string.Empty;
            return false;
        }

        target = match.Groups["target"].Value;
        solutionPlatform = match.Groups["platform"].Value;
        role = match.Groups["role"].Value;
        return true;
    }
}
