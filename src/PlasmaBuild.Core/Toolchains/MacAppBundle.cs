// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Globalization;
using System.Security;
using System.Text;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Toolchains;

/// <summary>
/// A file copied into an application bundle.
/// </summary>
/// <param name="Source">The file to copy.</param>
/// <param name="Destination">Where it goes inside the bundle.</param>
public sealed record BundleFile(string Source, string Destination);

/// <summary>
/// The layout of a macOS application bundle built from an executable, and the code that writes it.
/// </summary>
public sealed class MacAppBundle
{
    /// <summary>
    /// The bundle folder, <c>&lt;executable&gt;.app</c>.
    /// </summary>
    public required string BundlePath { get; init; }

    /// <summary>
    /// The generated Info.plist, or null when the target supplies its own (it is then one of <see cref="Files"/>).
    /// </summary>
    public string? InfoPlist { get; init; }

    /// <summary>
    /// Files copied into the bundle: the executable, frameworks, resources and a supplied Info.plist.
    /// </summary>
    public required IReadOnlyList<BundleFile> Files { get; init; }

    /// <summary>
    /// Path of <c>Contents/Info.plist</c>.
    /// </summary>
    public string InfoPlistPath => Path.Combine(BundlePath, "Contents", "Info.plist");

    /// <summary>
    /// Every file the bundle action writes.
    /// </summary>
    public IReadOnlyList<string> Outputs =>
        (InfoPlist != null ? [InfoPlistPath] : Array.Empty<string>())
            .Concat(Files.Select(file => file.Destination))
            .ToList();

    /// <summary>
    /// Lays out the bundle of <paramref name="executable"/>.
    /// </summary>
    /// <param name="executable">The linked executable; the bundle is created next to it.</param>
    /// <param name="settings">The target's macOS settings.</param>
    /// <param name="linkedLibraries">Dynamic libraries the executable links against.</param>
    /// <param name="projectRoot">Folder that relative resource, framework and Info.plist paths are resolved against.</param>
    public static MacAppBundle Create(
        string executable,
        MacTargetSettings settings,
        IEnumerable<string> linkedLibraries,
        string projectRoot)
    {
        var name = Path.GetFileName(executable);
        var bundle = executable + ".app";
        var contents = Path.Combine(bundle, "Contents");
        var files = new List<BundleFile> { new(executable, Path.Combine(contents, "MacOS", name)) };

        string? infoPlist = null;
        if (settings.InfoPlist != null)
        {
            files.Add(new BundleFile(Path.GetFullPath(settings.InfoPlist, projectRoot), Path.Combine(contents, "Info.plist")));
        }
        else
        {
            infoPlist = CreateInfoPlist(name, settings);
        }

        var frameworks = linkedLibraries.Concat(settings.BundleFrameworks)
            .Select(path => Path.GetFullPath(path, projectRoot))
            .Distinct(StringComparer.Ordinal);
        foreach (var framework in frameworks)
        {
            files.AddRange(Expand(framework, Path.Combine(contents, "Frameworks")));
        }

        foreach (var resource in settings.BundleResources)
        {
            files.AddRange(Expand(Path.GetFullPath(resource, projectRoot), Path.Combine(contents, "Resources")));
        }

        return new MacAppBundle { BundlePath = bundle, InfoPlist = infoPlist, Files = files };
    }

    /// <summary>
    /// The Info.plist of an application whose executable is <paramref name="executableName"/>.
    /// </summary>
    public static string CreateInfoPlist(string executableName, MacTargetSettings settings)
    {
        var version = settings.BundleVersion ?? "1.0";
        var entries = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["CFBundleDevelopmentRegion"] = "en",
            ["CFBundleExecutable"] = executableName,
            ["CFBundleIdentifier"] = settings.BundleIdentifier ?? "com.example." + ToIdentifier(executableName),
            ["CFBundleInfoDictionaryVersion"] = "6.0",
            ["CFBundleName"] = executableName,
            ["CFBundlePackageType"] = "APPL",
            ["CFBundleShortVersionString"] = version,
            ["CFBundleVersion"] = version,
            ["NSHighResolutionCapable"] = true
        };
        foreach (var (key, value) in settings.InfoPlistEntries)
        {
            entries[key] = value;
        }

        var plist = new StringBuilder();
        plist.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        plist.Append("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n");
        plist.Append("<plist version=\"1.0\">\n<dict>\n");
        foreach (var (key, value) in entries)
        {
            plist.Append($"\t<key>{SecurityElement.Escape(key)}</key>\n\t{FormatValue(value)}\n");
        }

        plist.Append("</dict>\n</plist>\n");
        return plist.ToString();
    }

    /// <summary>
    /// Writes the bundle: the Info.plist and every file, copying only files that changed. Every output is stamped
    /// with the current time so the bundle is up to date with the executable it was made from.
    /// </summary>
    public BuildStepResult Write()
    {
        try
        {
            var now = DateTime.UtcNow;
            if (InfoPlist != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(InfoPlistPath)!);
                if (!File.Exists(InfoPlistPath) || File.ReadAllText(InfoPlistPath) != InfoPlist)
                {
                    File.WriteAllText(InfoPlistPath, InfoPlist);
                }

                File.SetLastWriteTimeUtc(InfoPlistPath, now);
            }

            foreach (var file in Files)
            {
                if (!File.Exists(file.Source))
                {
                    return BuildStepResult.Failed($"Cannot bundle '{file.Source}': the file does not exist.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(file.Destination)!);
                var source = new FileInfo(file.Source);
                var destination = new FileInfo(file.Destination);
                if (!destination.Exists || destination.Length != source.Length || destination.LastWriteTimeUtc < source.LastWriteTimeUtc)
                {
                    source.CopyTo(destination.FullName, overwrite: true);
                }

                File.SetLastWriteTimeUtc(destination.FullName, now);
            }

            return BuildStepResult.Succeeded();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return BuildStepResult.Failed($"Cannot write the application bundle '{BundlePath}': {exception.Message}");
        }
    }

    // A file goes straight into the folder; a folder (such as a .framework) keeps its name and contents.
    private static IEnumerable<BundleFile> Expand(string path, string destinationFolder)
    {
        if (!Directory.Exists(path))
        {
            return [new BundleFile(path, Path.Combine(destinationFolder, Path.GetFileName(path)))];
        }

        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path))!;
        return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(file => new BundleFile(file, Path.Combine(destinationFolder, Path.GetRelativePath(parent, file))));
    }

    private static string FormatValue(object value) => value switch
    {
        bool flag => flag ? "<true/>" : "<false/>",
        int or long => $"<integer>{Convert.ToString(value, CultureInfo.InvariantCulture)}</integer>",
        _ => $"<string>{SecurityElement.Escape(Convert.ToString(value, CultureInfo.InvariantCulture))}</string>"
    };

    // Bundle identifiers allow letters, digits, hyphens and dots.
    private static string ToIdentifier(string name) =>
        new(name.Select(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.' ? character : '-').ToArray());
}
