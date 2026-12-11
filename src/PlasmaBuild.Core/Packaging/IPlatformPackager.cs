// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Security.Cryptography;
using System.Text;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Packaging;

/// <summary>
/// Packages targets built for a platform: turns the target's binary, runtime files and data into the platform's
/// package format (for example an Android APK or a console package).
/// </summary>
/// <remarks>
/// Packaging is part of the target's action graph. The steps run in order after the target's link and post-build
/// steps, and each step is skipped while its declared outputs are newer than its declared inputs and its
/// <see cref="BuildStep.Command"/> and inputs are unchanged. Declare every file a step reads (see
/// <see cref="PackageInputs"/>) and every file it writes, and put settings that change the package into the
/// command (see <see cref="PackageInputs.Fingerprint"/>), so packaging is incremental. Built-in platforms and
/// platform plugins (through <c>IPlatformPackagingProvider</c>) provide packagers.
/// </remarks>
public interface IPlatformPackager
{
    /// <summary>
    /// Platform this packager handles.
    /// </summary>
    TargetPlatform Platform { get; }

    /// <summary>
    /// Build steps that package the target, in the order they run. Returns no steps when the target is not
    /// packaged (see <see cref="PackagingSettings.Enabled"/>).
    /// </summary>
    IEnumerable<BuildStep> CreatePackageSteps(PackageRequest request);
}

/// <summary>
/// A target to package.
/// </summary>
public sealed class PackageRequest
{
    /// <summary>
    /// Target, created for <see cref="Context"/>.
    /// </summary>
    public required TargetRules Target { get; init; }

    /// <summary>
    /// Platform, architecture and configuration being built.
    /// </summary>
    public required BuildContext Context { get; init; }

    /// <summary>
    /// Toolchain the target is built with.
    /// </summary>
    public required IToolchain Toolchain { get; init; }

    /// <summary>
    /// Full path of the target's linked binary (executable or shared library).
    /// </summary>
    public required string PrimaryOutput { get; init; }

    /// <summary>
    /// Full paths of the libraries the target links against that are files: libraries of dependent targets and
    /// the modules' prebuilt libraries. Packagers pick the ones needed at run time (for example shared libraries).
    /// </summary>
    public IReadOnlyList<string> LinkedLibraries { get; init; } = [];

    /// <summary>
    /// The target's packaging settings.
    /// </summary>
    public PackagingSettings Settings => Target.Packaging;

    /// <summary>
    /// Output name of the target, without extension.
    /// </summary>
    public string OutputName => Target.OutputName ?? Target.Name;

    /// <summary>
    /// Full path of the directory the package is written to.
    /// </summary>
    public string PackageDirectory => GetFullPath(Settings.OutputDirectory ?? Target.OutputDirectory ?? Context.OutputDirectory);

    /// <summary>
    /// <see cref="PackagingSettings.DataDirectories"/> as full paths.
    /// </summary>
    public IReadOnlyList<string> DataDirectories => Settings.DataDirectories.Select(GetFullPath).ToList();

    /// <summary>
    /// <see cref="PackagingSettings.RuntimeFiles"/> as full paths.
    /// </summary>
    public IReadOnlyList<string> RuntimeFiles => Settings.RuntimeFiles.Select(GetFullPath).ToList();

    /// <summary>
    /// Resolves a path relative to the project root.
    /// </summary>
    public string GetFullPath(string path) => Path.GetFullPath(path, Context.ProjectRoot);
}

/// <summary>
/// Helpers for declaring packaging inputs.
/// </summary>
public static class PackageInputs
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// Every file under the given directories, as sorted full paths. Missing directories contribute nothing.
    /// </summary>
    public static IReadOnlyList<string> EnumerateFiles(IEnumerable<string> directories) =>
        directories
            .Select(directory => Path.GetFullPath(directory))
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            .Select(path => Path.GetFullPath(path))
            .Distinct(PathComparer)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// A short, stable hash of settings values, for a step's <see cref="BuildStep.Command"/> so that changing a
    /// setting packages again. Never pass secrets such as passwords.
    /// </summary>
    public static string Fingerprint(IEnumerable<string?> values)
    {
        var text = string.Join("\n", values.Select(value => value ?? "<null>"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }
}
