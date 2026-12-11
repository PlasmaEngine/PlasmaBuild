using System;
using System.Collections.Generic;

namespace PlasmaBuild.VisualStudio;

/// <summary>
/// Reads launch and deploy behaviour from the metadata of generated launcher projects, so no platform needs special
/// handling in the extension.
/// </summary>
internal static class LaunchMetadataRules
{
    /// <summary>
    /// Whether Visual Studio deploys a launcher before debugging, from its <c>PlasmaBuildDeployWithVisualStudio</c>
    /// property.
    /// </summary>
    internal static bool DeploysWithVisualStudio(string declaredValue) =>
        bool.TryParse(declaredValue, out var deploy) && deploy;

    /// <summary>
    /// Platform of a solution platform named <c>&lt;Platform&gt;-&lt;Architecture&gt;</c>, such as <c>Windows</c> for
    /// <c>Windows-x64</c>.
    /// </summary>
    internal static string GetPlatformName(string solutionPlatform)
    {
        var separator = solutionPlatform.IndexOf('-');
        return separator > 0 ? solutionPlatform.Substring(0, separator) : solutionPlatform;
    }

    /// <summary>
    /// Project platform to assume when the project system does not report one: the architecture of a
    /// <c>&lt;Platform&gt;-&lt;Architecture&gt;</c> solution platform, or the solution platform itself.
    /// </summary>
    internal static string GetProjectPlatform(string solutionPlatform)
    {
        if (string.IsNullOrWhiteSpace(solutionPlatform))
        {
            return "x64";
        }

        var separator = solutionPlatform.LastIndexOf('-');
        return separator >= 0 && separator < solutionPlatform.Length - 1
            ? solutionPlatform.Substring(separator + 1)
            : solutionPlatform;
    }

    /// <summary>
    /// Legacy solutions predate the launcher metadata: a target Visual Studio deploys has a <c>Deploy</c> project
    /// beside its <c>Build</c> project, for the same solution platform. Returns the index of that project, or -1.
    /// </summary>
    internal static int FindLegacyDeployProject(
        IReadOnlyList<(string Target, string SolutionPlatform, string? Role)> projects,
        string target,
        string solutionPlatform)
    {
        for (var index = 0; index < projects.Count; index++)
        {
            var project = projects[index];
            if (string.Equals(project.Role, "Deploy", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(project.Target, target, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(project.SolutionPlatform, solutionPlatform, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }
}
