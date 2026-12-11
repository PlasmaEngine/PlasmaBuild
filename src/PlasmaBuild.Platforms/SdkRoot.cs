// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Runtime.InteropServices;

namespace PlasmaBuild.Platforms;

/// <summary>
/// Optional studio-managed SDK tree (AutoSDK layout) that platform SDKs can use instead of a
/// machine-wide vendor install.
/// </summary>
/// <remarks>
/// The tree is laid out as <c>&lt;root&gt;/Host&lt;Os&gt;/&lt;PlatformFolder&gt;/&lt;Version&gt;/</c>. A platform
/// folder may contain <c>CurrentlyInstalled.txt</c> (first line: the active version) and
/// <c>OutputEnvVars.txt</c> (<c>NAME=VALUE</c> lines describing the active version's environment).
/// The root is opt-in through <see cref="EnvironmentVariable"/>; nothing is assumed when it is unset.
/// </remarks>
public static class SdkRoot
{
    /// <summary>
    /// Environment variable that points at the SDK root.
    /// </summary>
    public const string EnvironmentVariable = "PLASMABUILD_SDK_ROOT";

    /// <summary>
    /// Configured SDK root, or null when unset or missing.
    /// </summary>
    public static string? Directory
    {
        get
        {
            var root = Environment.GetEnvironmentVariable(EnvironmentVariable);
            return !string.IsNullOrWhiteSpace(root) && System.IO.Directory.Exists(root) ? Path.GetFullPath(root) : null;
        }
    }

    /// <summary>
    /// Host folder name for the current operating system.
    /// </summary>
    public static string HostFolder =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "HostWin64" :
        RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "HostMac" :
        "HostLinux";

    /// <summary>
    /// Resolves a platform SDK from the configured root.
    /// </summary>
    /// <param name="platformFolder">Platform folder name in the tree, e.g. <c>SamplePlatform</c>.</param>
    /// <param name="pinnedVersion">Version to use; null selects the installed version, then the newest.</param>
    public static SdkRootInstall? TryResolve(string platformFolder, string? pinnedVersion = null) =>
        Directory is { } root ? TryResolve(root, platformFolder, pinnedVersion) : null;

    /// <summary>
    /// Resolves a platform SDK from an explicit root.
    /// </summary>
    public static SdkRootInstall? TryResolve(string root, string platformFolder, string? pinnedVersion)
    {
        var platformDirectory = Path.Combine(root, HostFolder, platformFolder);
        if (!System.IO.Directory.Exists(platformDirectory))
        {
            return null;
        }

        var installedVersion = ReadFirstLine(Path.Combine(platformDirectory, "CurrentlyInstalled.txt"));
        var version = pinnedVersion ?? installedVersion ?? FindNewestVersion(platformDirectory);
        if (version == null)
        {
            return null;
        }

        var versionDirectory = Path.Combine(platformDirectory, version);
        if (!System.IO.Directory.Exists(versionDirectory))
        {
            return null;
        }

        // OutputEnvVars.txt describes the installed version only.
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var addPaths = new List<string>();
        var envVarsFile = Path.Combine(platformDirectory, "OutputEnvVars.txt");
        if (string.Equals(version, installedVersion, StringComparison.OrdinalIgnoreCase) && File.Exists(envVarsFile))
        {
            foreach (var line in File.ReadAllLines(envVarsFile))
            {
                var separator = line.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                var name = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                if (string.Equals(name, "ADDPATH", StringComparison.OrdinalIgnoreCase))
                {
                    addPaths.Add(value);
                }
                else if (!string.Equals(name, "STRIPPATH", StringComparison.OrdinalIgnoreCase))
                {
                    environment[name] = value;
                }
            }
        }

        return new SdkRootInstall(platformFolder, version, versionDirectory, environment, addPaths);
    }

    private static string? ReadFirstLine(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var line = File.ReadLines(path).FirstOrDefault()?.Trim();
        return string.IsNullOrEmpty(line) ? null : line;
    }

    private static string? FindNewestVersion(string platformDirectory)
    {
        return System.IO.Directory.GetDirectories(platformDirectory)
            .Select(Path.GetFileName)
            .Where(name => name != null && char.IsAsciiDigit(name[0]))
            .OrderByDescending(name => name, VersionStringComparer.Instance)
            .FirstOrDefault();
    }
}

/// <summary>
/// A platform SDK resolved from an <see cref="SdkRoot"/>.
/// </summary>
/// <param name="PlatformFolder">Platform folder name in the tree.</param>
/// <param name="Version">Selected version folder name.</param>
/// <param name="Directory">Full path of the version folder.</param>
/// <param name="EnvironmentVariables">Variables from <c>OutputEnvVars.txt</c> (installed version only).</param>
/// <param name="AddPaths">Directories the SDK expects on PATH.</param>
public sealed record SdkRootInstall(
    string PlatformFolder,
    string Version,
    string Directory,
    IReadOnlyDictionary<string, string> EnvironmentVariables,
    IReadOnlyList<string> AddPaths);

/// <summary>
/// Orders version-like strings (<c>10.00.00.40</c>, <c>250400</c>, <c>20.5.21</c>) numerically.
/// </summary>
public sealed class VersionStringComparer : IComparer<string?>
{
    public static VersionStringComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x == null) return -1;
        if (y == null) return 1;

        var left = x.Split('.', '_', '-');
        var right = y.Split('.', '_', '-');
        for (var i = 0; i < Math.Max(left.Length, right.Length); i++)
        {
            var a = i < left.Length ? left[i] : "0";
            var b = i < right.Length ? right[i] : "0";
            var result = long.TryParse(a, out var na) && long.TryParse(b, out var nb)
                ? na.CompareTo(nb)
                : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            if (result != 0)
            {
                return result;
            }
        }

        return 0;
    }
}
