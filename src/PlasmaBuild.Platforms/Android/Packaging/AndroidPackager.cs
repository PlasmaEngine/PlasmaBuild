// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// Packages Android targets that opt in (see <see cref="AndroidPackageSettings"/>) into a signed APK or App Bundle
/// as one packaging step whose inputs are the native libraries, data files, resources, manifest template and
/// keystore, so a change to any of them packages again.
/// </summary>
public sealed class AndroidPackager : IPlatformPackager
{
    private readonly IAndroidToolRunner _runner;
    private readonly Func<string, string?> _getEnvironment;

    public AndroidPackager()
        : this(new AndroidProcessRunner(), Environment.GetEnvironmentVariable)
    {
    }

    /// <param name="runner">Runs the SDK and JDK tools.</param>
    /// <param name="getEnvironment">Reads environment variables (SDK and JDK locations, signing overrides).</param>
    public AndroidPackager(IAndroidToolRunner runner, Func<string, string?> getEnvironment)
    {
        _runner = runner;
        _getEnvironment = getEnvironment;
    }

    /// <inheritdoc />
    public TargetPlatform Platform => TargetPlatform.Android;

    /// <summary>
    /// Whether a target is packaged: <see cref="PackagingSettings.Enabled"/>, or, when that is null, whether its rules
    /// created <see cref="AndroidPackageSettings"/>.
    /// </summary>
    public static bool IsPackaged(TargetRules target) =>
        target.Packaging.Enabled ?? target.Packaging.TryGet<AndroidPackageSettings>(out _);

    /// <inheritdoc />
    public IEnumerable<BuildStep> CreatePackageSteps(PackageRequest request)
    {
        if (!IsPackaged(request.Target))
        {
            return [];
        }

        if (request.Target.Type != TargetType.SharedLibrary)
        {
            throw new InvalidOperationException(
                $"Target '{request.Target.Name}' is packaged for Android, but it is a {request.Target.Type}. Android apps " +
                "load their native code from a shared library: set Type = TargetType.SharedLibrary for Android.");
        }

        var options = AndroidPackageOptions.Resolve(request.Target, request.Context, _getEnvironment);
        var contents = CollectContents(request, options);
        var inputs = contents.InputFiles.ToList();
        if (options.ManifestTemplate != null)
        {
            inputs.Add(options.ManifestTemplate);
        }

        if (options.SigningKey is { } key && File.Exists(key.KeystorePath))
        {
            inputs.Add(key.KeystorePath);
        }

        if (options.Format == AndroidPackageFormat.AppBundle && options.BundletoolPath != null)
        {
            inputs.Add(options.BundletoolPath);
        }

        var kind = options.Format == AndroidPackageFormat.AppBundle ? "App Bundle" : "APK";
        return
        [
            new BuildStep
            {
                Description = $"Package Android {kind} {Path.GetFileName(options.PackagePath)}",
                Command = $"managed:android-package:{options.TargetName}:{PackageInputs.Fingerprint(options.GetFingerprintValues())}",
                WorkingDirectory = request.Context.ProjectRoot,
                Inputs = inputs,
                Outputs = [options.PackagePath],
                ManagedAction = (_, ct) => new AndroidPackageBuilder(options, contents, _runner, _getEnvironment).BuildAsync(ct)
            }
        ];
    }

    /// <summary>
    /// The files that go into a target's package.
    /// </summary>
    public static AndroidPackageContents CollectContents(PackageRequest request, AndroidPackageOptions options)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var cxxRuntime = GetCxxSharedLibrary(request.Toolchain.SysrootPath, request.Context.Architecture);
        var outputDirectory = Path.GetDirectoryName(request.PrimaryOutput)!;
        var outputDirectoryLibraries = options.IncludeOutputDirectoryLibraries && Directory.Exists(outputDirectory)
            ? Directory.EnumerateFiles(outputDirectory, "*.so").OrderBy(path => path, StringComparer.Ordinal)
            : Enumerable.Empty<string>();

        // lib/<abi> is flat, so only the first library of each file name is packaged.
        var fileNames = new HashSet<string>(comparer) { options.NativeLibraryFileName };
        var sharedLibraries = new[] { cxxRuntime }
            .Concat(request.LinkedLibraries)
            .Concat(options.RuntimeFiles)
            .Concat(outputDirectoryLibraries)
            .Where(path => path != null && IsSharedLibrary(path) && !comparer.Equals(Path.GetFullPath(path), request.PrimaryOutput))
            .Select(path => path!)
            .Where(path => fileNames.Add(Path.GetFileName(path)))
            .ToList();

        // Data directories are merged into assets/; other runtime files go to its root.
        var entryNames = new HashSet<string>(StringComparer.Ordinal);
        var assets = options.DataDirectories
            .Where(Directory.Exists)
            .SelectMany(directory => PackageInputs.EnumerateFiles([directory])
                .Select(file => new AndroidPackageEntry(file, "assets/" + Path.GetRelativePath(directory, file).Replace('\\', '/'))))
            .Concat(options.RuntimeFiles.Where(path => !IsSharedLibrary(path))
                .Select(file => new AndroidPackageEntry(file, "assets/" + Path.GetFileName(file))))
            .Where(entry => entryNames.Add(entry.EntryName))
            .ToList();

        var resources = options.ResourceDirectory != null
            ? PackageInputs.EnumerateFiles([options.ResourceDirectory])
            : [];

        return new AndroidPackageContents
        {
            PrimaryLibrary = request.PrimaryOutput,
            SharedLibraries = sharedLibraries,
            Assets = assets,
            ResourceFiles = resources,
            StripTool = GetStripTool(request.Toolchain.SysrootPath)
        };
    }

    /// <summary>
    /// The NDK's shared C++ runtime for an architecture, which every library built with the NDK's default C++
    /// runtime needs; null when the sysroot doesn't have it.
    /// </summary>
    public static string? GetCxxSharedLibrary(string? sysroot, TargetArchitecture architecture)
    {
        if (string.IsNullOrEmpty(sysroot))
        {
            return null;
        }

        var triple = architecture switch
        {
            TargetArchitecture.ARM64 => "aarch64-linux-android",
            TargetArchitecture.ARMv7 => "arm-linux-androideabi",
            TargetArchitecture.X64 => "x86_64-linux-android",
            TargetArchitecture.X86 => "i686-linux-android",
            _ => null
        };
        var path = triple == null ? null : Path.Combine(sysroot, "usr", "lib", triple, "libc++_shared.so");
        return path != null && File.Exists(path) ? path : null;
    }

    private static string? GetStripTool(string? sysroot)
    {
        if (string.IsNullOrEmpty(sysroot))
        {
            return null;
        }

        var tool = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(sysroot))!, "bin",
            OperatingSystem.IsWindows() ? "llvm-strip.exe" : "llvm-strip");
        return File.Exists(tool) ? tool : null;
    }

    private static bool IsSharedLibrary(string path) =>
        Path.GetExtension(path).Equals(".so", StringComparison.OrdinalIgnoreCase);
}
