// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Platforms;

/// <summary>
/// Queries Visual Studio installations for vendor MSBuild platforms (for example console SDK integrations).
/// </summary>
public static class VisualStudioIntegration
{
    /// <summary>
    /// Whether any Visual Studio installation has the MSBuild C++ platform <paramref name="platformName"/>
    /// (<c>MSBuild\Microsoft\VC\&lt;toolset&gt;\Platforms\&lt;name&gt;</c>).
    /// </summary>
    public static bool IsPlatformInstalled(string platformName) =>
        GetVcTargetsDirectories().Any(directory => Directory.Exists(Path.Combine(directory, "Platforms", platformName)));

    private static IEnumerable<string> GetVcTargetsDirectories()
    {
        if (!OperatingSystem.IsWindows())
        {
            yield break;
        }

        var programFolders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        }.Where(path => !string.IsNullOrEmpty(path)).Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var programFolder in programFolders)
        {
            var visualStudioRoot = Path.Combine(programFolder, "Microsoft Visual Studio");
            if (!Directory.Exists(visualStudioRoot))
            {
                continue;
            }

            // <root>\<version>\<edition>\MSBuild\Microsoft\VC\<toolset>
            foreach (var edition in Directory.EnumerateDirectories(visualStudioRoot).SelectMany(SafeEnumerateDirectories))
            {
                var vcRoot = Path.Combine(edition, "MSBuild", "Microsoft", "VC");
                foreach (var toolset in SafeEnumerateDirectories(vcRoot))
                {
                    yield return toolset;
                }
            }
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.EnumerateDirectories(path).ToList() : [];
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }
}
