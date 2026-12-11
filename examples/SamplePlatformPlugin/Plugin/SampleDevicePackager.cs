// Sample PlasmaBuild platform plugin: packaging.

using System.IO.Compression;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Rules;

namespace SamplePlatformPlugin;

/// <summary>
/// Settings of the sample package. Rules set them with
/// <c>Packaging.Get&lt;SamplePlatformPlugin.SampleDevicePackageSettings&gt;()</c>.
/// </summary>
public sealed class SampleDevicePackageSettings
{
    /// <summary>
    /// Whether data files are compressed in the package.
    /// </summary>
    public bool CompressData { get; set; } = true;
}

/// <summary>
/// Packages executables as <c>&lt;OutputName&gt;.zip</c>: the executable and runtime files at the root, and the
/// target's data folders under <c>data/</c>.
/// </summary>
/// <remarks>
/// Packaging is a build step that runs after the link. Its inputs are every file that goes into the package and
/// its output is the package, so the build packages again only when one of them changes. Settings that change
/// the package go into the step's command, which is part of its up-to-date check.
/// </remarks>
public sealed class SampleDevicePackager : IPlatformPackager
{
    /// <inheritdoc />
    public TargetPlatform Platform => SampleDevicePlugin.Platform;

    /// <inheritdoc />
    public IEnumerable<BuildStep> CreatePackageSteps(PackageRequest request)
    {
        // Like a console platform, every executable is packaged unless its rules set Packaging.Enabled = false.
        if (request.Settings.Enabled == false || request.Target.Type != TargetType.Executable)
        {
            yield break;
        }

        var settings = request.Settings.TryGet<SampleDevicePackageSettings>(out var configured)
            ? configured
            : new SampleDevicePackageSettings();
        var package = GetPackagePath(request.PackageDirectory, request.OutputName);
        var entries = CollectEntries(request);
        yield return new BuildStep
        {
            Description = $"Package {Path.GetFileName(package)}",
            Command = $"managed:sample-device-package:{request.OutputName}:" +
                PackageInputs.Fingerprint(["v1", settings.CompressData.ToString()]),
            WorkingDirectory = request.Context.ProjectRoot,
            Inputs = entries.Select(entry => entry.SourcePath).ToList(),
            Outputs = [package],
            ManagedAction = (_, ct) => Task.Run(() => WritePackage(package, entries, settings), ct)
        };
    }

    /// <summary>
    /// Where a target's package is written.
    /// </summary>
    public static string GetPackagePath(string packageDirectory, string outputName) =>
        Path.Combine(packageDirectory, outputName + ".zip");

    private static List<(string SourcePath, string EntryName)> CollectEntries(PackageRequest request)
    {
        var entries = new List<(string SourcePath, string EntryName)>
        {
            (request.PrimaryOutput, Path.GetFileName(request.PrimaryOutput))
        };
        entries.AddRange(request.RuntimeFiles.Select(file => (file, Path.GetFileName(file))));
        foreach (var directory in request.DataDirectories)
        {
            entries.AddRange(PackageInputs.EnumerateFiles([directory])
                .Select(file => (file, "data/" + Path.GetRelativePath(directory, file).Replace('\\', '/'))));
        }

        return entries;
    }

    private static BuildStepResult WritePackage(
        string package,
        IReadOnlyList<(string SourcePath, string EntryName)> entries,
        SampleDevicePackageSettings settings)
    {
        // Write next to the package and move it into place, so a failed step never leaves a partial package.
        Directory.CreateDirectory(Path.GetDirectoryName(package)!);
        var temporary = package + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                foreach (var (source, entryName) in entries)
                {
                    var compress = !entryName.StartsWith("data/", StringComparison.Ordinal) || settings.CompressData;
                    zip.CreateEntryFromFile(source, entryName, compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
                }
            }

            File.Move(temporary, package, overwrite: true);
            return BuildStepResult.Succeeded($"Packaged {entries.Count} files into {package}");
        }
        catch (IOException exception)
        {
            return BuildStepResult.Failed($"Could not write {package}: {exception.Message}");
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
