// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// What goes into an Android package, collected when the action graph is built.
/// </summary>
public sealed class AndroidPackageContents
{
    /// <summary>
    /// The target's library, packaged as <see cref="AndroidPackageOptions.NativeLibraryFileName"/>.
    /// </summary>
    public required string PrimaryLibrary { get; init; }

    /// <summary>
    /// Other shared libraries packaged next to it under their own file names (the C++ runtime, linked and
    /// runtime libraries).
    /// </summary>
    public IReadOnlyList<string> SharedLibraries { get; init; } = [];

    /// <summary>
    /// Files packaged under <c>assets/</c>, by source path and entry name.
    /// </summary>
    public IReadOnlyList<AndroidPackageEntry> Assets { get; init; } = [];

    /// <summary>
    /// Files of the resource directory.
    /// </summary>
    public IReadOnlyList<string> ResourceFiles { get; init; } = [];

    /// <summary>
    /// llvm-strip of the NDK, or null when it wasn't found.
    /// </summary>
    public string? StripTool { get; init; }

    /// <summary>
    /// Every file the package is made from, for the packaging step's inputs.
    /// </summary>
    public IEnumerable<string> InputFiles =>
        SharedLibraries.Prepend(PrimaryLibrary).Concat(Assets.Select(asset => asset.SourcePath)).Concat(ResourceFiles);
}

/// <summary>
/// A file and its name inside a package.
/// </summary>
public sealed record AndroidPackageEntry(string SourcePath, string EntryName);

/// <summary>
/// Builds a signed APK or App Bundle: stages the native libraries, writes the manifest, compiles resources with
/// aapt2 and assembles, aligns and signs the package.
/// </summary>
public sealed class AndroidPackageBuilder
{
    /// <summary>
    /// Native libraries are aligned for 16 KB memory pages, which Google Play requires.
    /// </summary>
    public const int PageSizeKilobytes = 16;

    // The signing tools read the resolved passwords from these variables of their own environment only, never
    // from the command line.
    internal const string StorePasswordVariable = "PLASMABUILD_ANDROID_SIGNING_STORE_PASS";
    internal const string KeyPasswordVariable = "PLASMABUILD_ANDROID_SIGNING_KEY_PASS";

    // Google Play keeps native libraries uncompressed and 16 KB aligned in the APKs it generates from a bundle.
    private const string BundleConfigJson = """
        {
          "optimizations": {
            "uncompressNativeLibraries": { "enabled": true, "alignment": "PAGE_ALIGNMENT_16K" }
          }
        }
        """;

    private static readonly HashSet<string> StoredExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".ogg", ".mp3", ".mp4", ".m4a", ".zip", ".gz", ".7z", ".jar", ".ktx2", ".basis"
    };

    private readonly AndroidPackageOptions _options;
    private readonly AndroidPackageContents _contents;
    private readonly IAndroidToolRunner _runner;
    private readonly Func<string, string?> _getEnvironment;
    private readonly StringBuilder _log = new();
    private readonly List<string> _secrets = [];

    public AndroidPackageBuilder(
        AndroidPackageOptions options,
        AndroidPackageContents contents,
        IAndroidToolRunner runner,
        Func<string, string?>? getEnvironment = null)
    {
        _options = options;
        _contents = contents;
        _runner = runner;
        _getEnvironment = getEnvironment ?? Environment.GetEnvironmentVariable;
    }

    private string ContentDirectory => Path.Combine(_options.StagingDirectory, "content");

    /// <summary>
    /// Builds the package at <see cref="AndroidPackageOptions.PackagePath"/>. The package is replaced only when
    /// every step succeeds.
    /// </summary>
    public async Task<BuildStepResult> BuildAsync(CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            if (_options.Validate() is { } problem)
            {
                return BuildStepResult.Failed(problem);
            }

            var sdkRoot = AndroidSdkTools.FindSdkRoot(_getEnvironment) ?? throw new AndroidToolNotFoundException(
                "No Android SDK was found. Set ANDROID_HOME to the Android SDK, or install Android Studio.");
            var sdk = AndroidSdkTools.Discover(sdkRoot, _options.TargetSdkVersion);
            var jdk = AndroidJdk.Discover(_getEnvironment);
            Log($"Packaging {_options.TargetName} as {(_options.Format == AndroidPackageFormat.AppBundle ? "an App Bundle" : "an APK")} " +
                $"({_options.Configuration}, {_options.Abi}) with build-tools {Path.GetFileName(sdk.BuildToolsDirectory)} " +
                $"and {Path.GetFileName(sdk.PlatformDirectory)}.");

            DeleteFile(_options.PackagePath);
            PrepareStagingDirectory();
            if (!await StageNativeLibrariesAsync(jdk, ct))
            {
                return Fail();
            }

            var manifest = Path.Combine(_options.StagingDirectory, "AndroidManifest.xml");
            File.WriteAllText(manifest, AndroidManifestWriter.CreateManifest(_options), new UTF8Encoding(false));
            var (resourcesCompiled, compiledResources) = await CompileResourcesAsync(sdk, jdk, ct);
            if (!resourcesCompiled)
            {
                return Fail();
            }

            var signing = await PrepareSigningAsync(jdk, ct);
            if (signing == null)
            {
                return Fail();
            }

            var built = _options.Format == AndroidPackageFormat.AppBundle
                ? await BuildAppBundleAsync(sdk, jdk, manifest, compiledResources, signing, ct)
                : await BuildApkAsync(sdk, jdk, manifest, compiledResources, signing, ct);
            if (built == null)
            {
                return Fail();
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_options.PackagePath)!);
            File.Move(built, _options.PackagePath, overwrite: true);
            Log($"Built {_options.PackagePath} ({new FileInfo(_options.PackagePath).Length:N0} bytes) in {timer.Elapsed.TotalSeconds:0.0}s.");
            return BuildStepResult.Succeeded(_log.ToString());
        }
        catch (Exception exception) when (exception is AndroidToolNotFoundException or IOException or
            InvalidOperationException or InvalidDataException or UnauthorizedAccessException or HttpRequestException)
        {
            Log(exception.Message);
            return Fail();
        }
    }

    private BuildStepResult Fail() => BuildStepResult.Failed(Redact(_log.ToString()));

    private void PrepareStagingDirectory()
    {
        if (Directory.Exists(ContentDirectory))
        {
            Directory.Delete(ContentDirectory, recursive: true);
        }

        Directory.CreateDirectory(ContentDirectory);
    }

    private async Task<bool> StageNativeLibrariesAsync(AndroidJdk jdk, CancellationToken ct)
    {
        var libraryDirectory = Path.Combine(ContentDirectory, "lib", _options.Abi);
        Directory.CreateDirectory(libraryDirectory);
        var libraries = _contents.SharedLibraries
            .Select(library => (Source: library, Name: Path.GetFileName(library)))
            .Prepend((Source: _contents.PrimaryLibrary, Name: _options.NativeLibraryFileName));

        if (_options.StripMode != null && _contents.StripTool == null)
        {
            Log("The NDK's llvm-strip was not found: packaging the native libraries unstripped.");
        }

        foreach (var (source, name) in libraries)
        {
            if (!File.Exists(source))
            {
                Log($"The native library '{source}' does not exist.");
                return false;
            }

            var staged = Path.Combine(libraryDirectory, name);
            if (_options.StripMode == null || _contents.StripTool == null)
            {
                File.Copy(source, staged, overwrite: true);
                continue;
            }

            if (!await RunToolAsync("llvm-strip", _contents.StripTool, [_options.StripMode, "-o", staged, source], jdk, ct: ct))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Compiles the resource directory into a zip of compiled resources, which is null when there are none.
    /// </summary>
    private async Task<(bool Success, string? CompiledResources)> CompileResourcesAsync(
        AndroidSdkTools sdk,
        AndroidJdk jdk,
        CancellationToken ct)
    {
        if (_options.ResourceDirectory == null || _contents.ResourceFiles.Count == 0)
        {
            return (true, null);
        }

        var resourceDirectory = Path.Combine(_options.StagingDirectory, "res");
        if (Directory.Exists(resourceDirectory))
        {
            Directory.Delete(resourceDirectory, recursive: true);
        }

        foreach (var file in _contents.ResourceFiles)
        {
            var relative = Path.GetRelativePath(_options.ResourceDirectory, file);
            var staged = Path.Combine(resourceDirectory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
            var isValueResource = Path.GetExtension(file).Equals(".xml", StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(Path.GetDirectoryName(relative) ?? "").StartsWith("values", StringComparison.Ordinal);
            if (isValueResource)
            {
                File.WriteAllText(staged, AndroidManifestWriter.ApplyToValueResource(File.ReadAllText(file), _options),
                    new UTF8Encoding(false));
            }
            else
            {
                File.Copy(file, staged, overwrite: true);
            }
        }

        var compiled = Path.Combine(_options.StagingDirectory, "compiled-res.zip");
        DeleteFile(compiled);
        return await RunToolAsync("aapt2 compile", sdk.Aapt2, ["compile", "--dir", resourceDirectory, "-o", compiled], jdk, ct: ct)
            ? (true, compiled)
            : (false, null);
    }

    private async Task<AndroidSigningKey?> PrepareSigningAsync(AndroidJdk jdk, CancellationToken ct)
    {
        var key = _options.SigningKey!;
        if (key.IsDebugKey && !File.Exists(key.KeystorePath))
        {
            Log($"Creating the debug keystore {key.KeystorePath}.");
        }

        return await key.EnsureDebugKeystoreAsync(arguments => RunToolAsync("keytool", jdk.Keytool, arguments, jdk, ct: ct))
            ? key
            : null;
    }

    private IReadOnlyDictionary<string, string> GetSigningEnvironment(AndroidSigningKey key)
    {
        var storePassword = AndroidSigningKey.ResolvePassword(key.KeystorePassword ?? "", _getEnvironment);
        var keyPassword = key.KeyPassword is { Length: > 0 } specification
            ? AndroidSigningKey.ResolvePassword(specification, _getEnvironment)
            : storePassword;
        if (!key.IsDebugKey)
        {
            _secrets.Add(storePassword);
            _secrets.Add(keyPassword);
        }

        return new Dictionary<string, string>
        {
            [StorePasswordVariable] = storePassword,
            [KeyPasswordVariable] = keyPassword
        };
    }

    private async Task<string?> BuildApkAsync(
        AndroidSdkTools sdk,
        AndroidJdk jdk,
        string manifest,
        string? compiledResources,
        AndroidSigningKey key,
        CancellationToken ct)
    {
        var linked = Path.Combine(_options.StagingDirectory, "linked.apk");
        var unaligned = Path.Combine(_options.StagingDirectory, "unaligned.apk");
        var aligned = Path.Combine(_options.StagingDirectory, "package.apk");
        if (!await LinkResourcesAsync(sdk, jdk, manifest, compiledResources, linked, protoFormat: false, ct))
        {
            return null;
        }

        // Native libraries stay uncompressed so zipalign can align them for the device to map them from the APK.
        WriteZip(unaligned, zip =>
        {
            CopyZipEntries(linked, zip, name => name);
            AddNativeLibraries(zip);
            AddAssets(zip);
        });

        var pageSize = PageSizeKilobytes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        DeleteFile(aligned);
        var signArguments = new List<string> { "sign", "--ks", key.KeystorePath };
        if (!string.IsNullOrWhiteSpace(key.KeyAlias))
        {
            signArguments.AddRange(["--ks-key-alias", key.KeyAlias]);
        }

        signArguments.AddRange(["--ks-pass", $"env:{StorePasswordVariable}", "--key-pass", $"env:{KeyPasswordVariable}", aligned]);
        return await RunToolAsync("zipalign", sdk.Zipalign, ["-f", "-P", pageSize, "4", unaligned, aligned], jdk, ct: ct) &&
            await RunToolAsync("apksigner", sdk.Apksigner, signArguments, jdk, GetSigningEnvironment(key), ct) &&
            await RunToolAsync("apksigner verify", sdk.Apksigner, ["verify", aligned], jdk, ct: ct)
            ? aligned
            : null;
    }

    private async Task<string?> BuildAppBundleAsync(
        AndroidSdkTools sdk,
        AndroidJdk jdk,
        string manifest,
        string? compiledResources,
        AndroidSigningKey key,
        CancellationToken ct)
    {
        var linked = Path.Combine(_options.StagingDirectory, "linked-proto.apk");
        var baseModule = Path.Combine(_options.StagingDirectory, "base.zip");
        var bundleConfig = Path.Combine(_options.StagingDirectory, "BundleConfig.json");
        var unsigned = Path.Combine(_options.StagingDirectory, "unsigned.aab");
        var signed = Path.Combine(_options.StagingDirectory, "package.aab");
        if (!await LinkResourcesAsync(sdk, jdk, manifest, compiledResources, linked, protoFormat: true, ct))
        {
            return null;
        }

        // A bundle module keeps its manifest under manifest/ and everything else where the APK has it.
        WriteZip(baseModule, zip =>
        {
            CopyZipEntries(linked, zip, name => name == "AndroidManifest.xml" ? "manifest/AndroidManifest.xml" : name);
            AddNativeLibraries(zip);
            AddAssets(zip);
        });
        File.WriteAllText(bundleConfig, BundleConfigJson, new UTF8Encoding(false));
        DeleteFile(unsigned);
        DeleteFile(signed);

        var bundletool = await AndroidBundletool.EnsureAsync(_options.BundletoolPath, Log, ct);
        if (!await RunToolAsync("bundletool build-bundle", jdk.Java,
            ["-jar", bundletool, "build-bundle", $"--modules={baseModule}", $"--config={bundleConfig}", $"--output={unsigned}", "--overwrite"],
            jdk, ct: ct))
        {
            return null;
        }

        if (!await RunToolAsync("jarsigner", jdk.Jarsigner,
            [
                "-keystore", key.KeystorePath, "-storepass:env", StorePasswordVariable, "-keypass:env", KeyPasswordVariable,
                "-signedjar", signed, unsigned, key.KeyAlias!
            ], jdk, GetSigningEnvironment(key), ct) ||
            !await RunToolAsync("jarsigner verify", jdk.Jarsigner, ["-verify", signed], jdk, ct: ct))
        {
            return null;
        }

        // jarsigner also verifies an unsigned bundle, so check for the signature block.
        using (var bundle = ZipFile.OpenRead(signed))
        {
            if (!bundle.Entries.Any(entry => entry.FullName.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase) &&
                    Path.GetExtension(entry.Name).ToUpperInvariant() is ".RSA" or ".EC" or ".DSA"))
            {
                Log("The signed App Bundle has no signature block.");
                return null;
            }
        }

        return signed;
    }

    private Task<bool> LinkResourcesAsync(
        AndroidSdkTools sdk,
        AndroidJdk jdk,
        string manifest,
        string? compiledResources,
        string output,
        bool protoFormat,
        CancellationToken ct)
    {
        DeleteFile(output);
        var arguments = new List<string> { "link", "-o", output, "-I", sdk.AndroidJar, "--manifest", manifest };
        if (protoFormat)
        {
            arguments.Add("--proto-format");
        }

        if (compiledResources != null)
        {
            arguments.Add(compiledResources);
        }

        return RunToolAsync(protoFormat ? "aapt2 link (bundle format)" : "aapt2 link", sdk.Aapt2, arguments, jdk, ct: ct);
    }

    private void AddNativeLibraries(ZipArchive zip)
    {
        var libraryDirectory = Path.Combine(ContentDirectory, "lib", _options.Abi);
        foreach (var library in Directory.EnumerateFiles(libraryDirectory).OrderBy(path => path, StringComparer.Ordinal))
        {
            AddEntry(zip, library, $"lib/{_options.Abi}/{Path.GetFileName(library)}", CompressionLevel.NoCompression);
        }
    }

    private void AddAssets(ZipArchive zip)
    {
        foreach (var asset in _contents.Assets)
        {
            var compression = StoredExtensions.Contains(Path.GetExtension(asset.SourcePath)) || new FileInfo(asset.SourcePath).Length == 0
                ? CompressionLevel.NoCompression
                : CompressionLevel.Optimal;
            AddEntry(zip, asset.SourcePath, asset.EntryName, compression);
        }
    }

    private async Task<bool> RunToolAsync(
        string description,
        string executable,
        IReadOnlyList<string> arguments,
        AndroidJdk jdk,
        IReadOnlyDictionary<string, string>? environment = null,
        CancellationToken ct = default)
    {
        // apksigner and the other SDK scripts find Java through JAVA_HOME.
        var toolEnvironment = new Dictionary<string, string>(environment ?? new Dictionary<string, string>())
        {
            ["JAVA_HOME"] = jdk.Root
        };

        var timer = Stopwatch.StartNew();
        var result = await _runner.RunAsync(executable, arguments, _options.ProjectRoot, toolEnvironment, ct: ct);
        if (!string.IsNullOrWhiteSpace(result.Output))
        {
            _log.Append(Redact(result.Output));
            if (!result.Output.EndsWith('\n'))
            {
                _log.AppendLine();
            }
        }

        Log($"{description} exited with code {result.ExitCode} after {timer.Elapsed.TotalSeconds:0.0}s.");
        return result.ExitCode == 0;
    }

    private void Log(string line) => _log.AppendLine(line);

    private string Redact(string text)
    {
        foreach (var secret in _secrets.Where(secret => secret.Length > 0))
        {
            text = text.Replace(secret, "<redacted>", StringComparison.Ordinal);
        }

        return text;
    }

    private static void DeleteFile(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void WriteZip(string path, Action<ZipArchive> write)
    {
        DeleteFile(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        write(zip);
    }

    // Copies the entries of an aapt2 output under new names; entries aapt2 stored uncompressed stay uncompressed.
    private static void CopyZipEntries(string source, ZipArchive target, Func<string, string> getEntryName)
    {
        using var input = ZipFile.OpenRead(source);
        foreach (var entry in input.Entries)
        {
            var compression = entry.CompressedLength < entry.Length ? CompressionLevel.Optimal : CompressionLevel.NoCompression;
            using var from = entry.Open();
            using var to = target.CreateEntry(getEntryName(entry.FullName), compression).Open();
            from.CopyTo(to);
        }
    }

    private static void AddEntry(ZipArchive zip, string source, string entryName, CompressionLevel compression)
    {
        using var from = File.OpenRead(source);
        using var to = zip.CreateEntry(entryName, compression).Open();
        from.CopyTo(to);
    }
}
