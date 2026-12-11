// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// The Android packaging settings of a target, resolved for a build context: defaults filled in, environment
/// overrides applied and paths made absolute. Shared by the packager and the deployer.
/// </summary>
public sealed class AndroidPackageOptions
{
    private const string DefaultPackagePrefix = "com.example.";

    public required string TargetName { get; init; }
    public required BuildConfiguration Configuration { get; init; }
    public required TargetArchitecture Architecture { get; init; }
    public required string ProjectRoot { get; init; }

    /// <summary>
    /// Application id (manifest <c>package</c>).
    /// </summary>
    public required string PackageName { get; init; }

    public required string AppLabel { get; init; }
    public required string VersionName { get; init; }
    public required int VersionCode { get; init; }
    public required int MinSdkVersion { get; init; }
    public required int TargetSdkVersion { get; init; }
    public required AndroidPackageFormat Format { get; init; }
    public required bool Debuggable { get; init; }
    public string? Orientation { get; init; }
    public required string ActivityName { get; init; }

    /// <summary>
    /// <c>android.app.lib_name</c>: the target's library is packaged as <c>lib&lt;name&gt;.so</c>.
    /// </summary>
    public required string NativeLibraryName { get; init; }

    public string? ManifestTemplate { get; init; }
    public string? ResourceDirectory { get; init; }
    public IReadOnlyDictionary<string, string> TemplateValues { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<string> DataDirectories { get; init; } = [];
    public IReadOnlyList<string> RuntimeFiles { get; init; } = [];
    public bool IncludeOutputDirectoryLibraries { get; init; }

    /// <summary>
    /// llvm-strip option for packaged libraries, or null to package them as built.
    /// </summary>
    public string? StripMode { get; init; }

    /// <summary>
    /// Signing key, or null when a release key is required but none is configured.
    /// </summary>
    public AndroidSigningKey? SigningKey { get; init; }

    /// <summary>
    /// Configured bundletool jar, or null to use the pinned download.
    /// </summary>
    public string? BundletoolPath { get; init; }

    /// <summary>
    /// Full path of the package written by the build.
    /// </summary>
    public required string PackagePath { get; init; }

    /// <summary>
    /// Folder for intermediate packaging files.
    /// </summary>
    public required string StagingDirectory { get; init; }

    /// <summary>
    /// Android ABI folder name of <see cref="Architecture"/>, e.g. <c>arm64-v8a</c>.
    /// </summary>
    public string Abi => GetAbi(Architecture);

    /// <summary>
    /// Google Play rejects the debug key, so App Bundles and Shipping packages need a release key.
    /// </summary>
    public bool RequiresReleaseKey => Format == AndroidPackageFormat.AppBundle || Configuration == BuildConfiguration.Shipping;

    /// <summary>
    /// Native libraries are extracted at install for debuggable apps, so debuggers find them, and mapped
    /// straight from the APK otherwise.
    /// </summary>
    public bool ExtractNativeLibs => Debuggable;

    /// <summary>
    /// File name of the target's library inside the package.
    /// </summary>
    public string NativeLibraryFileName => $"lib{NativeLibraryName}.so";

    /// <summary>
    /// Resolves a target's settings for a context.
    /// </summary>
    /// <param name="target">Target, created for <paramref name="context"/>.</param>
    /// <param name="context">Build context.</param>
    /// <param name="getEnvironment">Reads environment variables; null reads the process environment.</param>
    public static AndroidPackageOptions Resolve(
        TargetRules target,
        BuildContext context,
        Func<string, string?>? getEnvironment = null)
    {
        getEnvironment ??= Environment.GetEnvironmentVariable;
        var packaging = target.Packaging;
        var android = packaging.TryGet<AndroidPackageSettings>(out var settings) ? settings : new AndroidPackageSettings();
        string FullPath(string path) => Path.GetFullPath(path, context.ProjectRoot);
        string? Override(string variable, string? value) =>
            getEnvironment(variable) is { Length: > 0 } environmentValue ? environmentValue : value;

        var outputName = target.OutputName ?? target.Name;
        var format = ParseFormat(getEnvironment(AndroidPackageEnvironment.Format)) ?? android.Format ??
            (context.Configuration == BuildConfiguration.Shipping ? AndroidPackageFormat.AppBundle : AndroidPackageFormat.Apk);
        var packageDirectory = FullPath(packaging.OutputDirectory ?? target.OutputDirectory ?? context.OutputDirectory);
        var requiresReleaseKey = format == AndroidPackageFormat.AppBundle || context.Configuration == BuildConfiguration.Shipping;

        var keystore = Override(AndroidPackageEnvironment.Keystore, android.KeystorePath);
        AndroidSigningKey? signingKey;
        if (!string.IsNullOrWhiteSpace(keystore))
        {
            signingKey = new AndroidSigningKey
            {
                KeystorePath = FullPath(keystore),
                KeyAlias = Override(AndroidPackageEnvironment.KeyAlias, android.KeyAlias),
                KeystorePassword = Override(AndroidPackageEnvironment.KeystorePassword, android.KeystorePassword),
                KeyPassword = Override(AndroidPackageEnvironment.KeyPassword, android.KeyPassword),
                IsDebugKey = false
            };
        }
        else
        {
            signingKey = requiresReleaseKey ? null : AndroidSigningKey.Debug(getEnvironment);
        }

        var bundletool = Override(AndroidPackageEnvironment.Bundletool, android.BundletoolPath);
        return new AndroidPackageOptions
        {
            TargetName = target.Name,
            Configuration = context.Configuration,
            Architecture = context.Architecture,
            ProjectRoot = context.ProjectRoot,
            PackageName = packaging.ApplicationId ?? DefaultPackagePrefix + SanitizePackageSegment(target.Name),
            AppLabel = packaging.DisplayName ?? target.Name,
            VersionName = packaging.Version ?? "1.0",
            VersionCode = packaging.VersionCode ?? 1,
            MinSdkVersion = android.MinSdkVersion ?? target.AndroidMinSdkVersion ?? AndroidNdkToolchain.DefaultApiLevel,
            TargetSdkVersion = android.TargetSdkVersion,
            Format = format,
            Debuggable = android.Debuggable ?? context.Configuration != BuildConfiguration.Shipping,
            Orientation = android.Orientation,
            ActivityName = android.ActivityName ?? AndroidPackageSettings.NativeActivity,
            NativeLibraryName = android.NativeLibraryName ?? StripLibraryAffixes(outputName),
            ManifestTemplate = android.ManifestTemplate is { } template ? FullPath(template) : null,
            ResourceDirectory = android.ResourceDirectory is { } resources ? FullPath(resources) : null,
            TemplateValues = new Dictionary<string, string>(android.TemplateValues, StringComparer.Ordinal),
            DataDirectories = packaging.DataDirectories.Select(FullPath).ToList(),
            RuntimeFiles = packaging.RuntimeFiles.Select(FullPath).ToList(),
            IncludeOutputDirectoryLibraries = android.IncludeOutputDirectoryLibraries,
            StripMode = GetStripMode(android.StripLibraries, context.Configuration),
            SigningKey = signingKey,
            BundletoolPath = string.IsNullOrWhiteSpace(bundletool) ? null : FullPath(bundletool),
            PackagePath = Path.Combine(packageDirectory, outputName + (format == AndroidPackageFormat.AppBundle ? ".aab" : ".apk")),
            StagingDirectory = Path.Combine(context.IntermediateDirectory, "Android", outputName)
        };
    }

    /// <summary>
    /// Problems that stop packaging, such as a missing release key, or null when the options can be packaged.
    /// </summary>
    public string? Validate()
    {
        var problems = new List<string>();
        if (!IsValidPackageName(PackageName))
        {
            problems.Add($"'{PackageName}' is not a valid Android application id. Use at least two dot-separated segments " +
                "of letters, digits and underscores, each starting with a letter (Packaging.ApplicationId).");
        }

        if (VersionCode < 1)
        {
            problems.Add($"The version code must be at least 1 (Packaging.VersionCode is {VersionCode}).");
        }

        if (MinSdkVersion > TargetSdkVersion)
        {
            problems.Add($"MinSdkVersion {MinSdkVersion} is newer than TargetSdkVersion {TargetSdkVersion}.");
        }

        var packageKind = Format == AndroidPackageFormat.AppBundle ? "Android App Bundles" : "Shipping Android packages";
        if (RequiresReleaseKey && PackageName.StartsWith(DefaultPackagePrefix, StringComparison.Ordinal))
        {
            problems.Add($"{packageKind} need an application id of their own; '{PackageName}' is a placeholder. " +
                "Set Packaging.ApplicationId.");
        }

        if (SigningKey == null)
        {
            problems.Add($"{packageKind} need a release key, because Google Play rejects the debug key. Set " +
                "AndroidPackageSettings.KeystorePath and KeyAlias, or the environment variables " +
                $"{AndroidPackageEnvironment.Keystore}, {AndroidPackageEnvironment.KeyAlias} and " +
                $"{AndroidPackageEnvironment.KeystorePassword}.");
        }
        else if (!SigningKey.IsDebugKey)
        {
            if (!File.Exists(SigningKey.KeystorePath))
            {
                problems.Add($"The Android keystore '{SigningKey.KeystorePath}' does not exist.");
            }

            if (string.IsNullOrWhiteSpace(SigningKey.KeystorePassword))
            {
                problems.Add($"The Android keystore '{SigningKey.KeystorePath}' needs a password: set " +
                    $"{AndroidPackageEnvironment.KeystorePassword} or AndroidPackageSettings.KeystorePassword " +
                    "(env:VARIABLE or file:path).");
            }

            if (Format == AndroidPackageFormat.AppBundle && string.IsNullOrWhiteSpace(SigningKey.KeyAlias))
            {
                problems.Add("App Bundles are signed with jarsigner, which needs the key alias: set " +
                    $"{AndroidPackageEnvironment.KeyAlias} or AndroidPackageSettings.KeyAlias.");
            }
        }

        return problems.Count == 0 ? null : string.Join(Environment.NewLine, problems);
    }

    /// <summary>
    /// Values that change the package, for the packaging step's command, so a change packages again. Passwords
    /// are left out.
    /// </summary>
    public IEnumerable<string?> GetFingerprintValues()
    {
        yield return "android-package-v1";
        yield return PackageName;
        yield return AppLabel;
        yield return VersionName;
        yield return VersionCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        yield return MinSdkVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
        yield return TargetSdkVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
        yield return Format.ToString();
        yield return Debuggable.ToString();
        yield return Orientation;
        yield return ActivityName;
        yield return NativeLibraryName;
        yield return Abi;
        yield return StripMode;
        yield return SigningKey?.KeystorePath;
        yield return SigningKey?.KeyAlias;
        yield return BundletoolPath ?? AndroidBundletool.Version;
        foreach (var (key, value) in TemplateValues.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            yield return $"{key}={value}";
        }
    }

    /// <summary>
    /// Android ABI folder name of an architecture.
    /// </summary>
    public static string GetAbi(TargetArchitecture architecture) => architecture switch
    {
        TargetArchitecture.ARM64 => "arm64-v8a",
        TargetArchitecture.ARMv7 => "armeabi-v7a",
        TargetArchitecture.X64 => "x86_64",
        TargetArchitecture.X86 => "x86",
        _ => throw new NotSupportedException($"Android does not support the {architecture} architecture.")
    };

    /// <summary>
    /// Whether a string is a valid Android application id.
    /// </summary>
    public static bool IsValidPackageName(string value)
    {
        var segments = value.Split('.');
        return segments.Length >= 2 && segments.All(segment =>
            segment.Length > 0 && char.IsAsciiLetter(segment[0]) && segment.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'));
    }

    private static string SanitizePackageSegment(string value)
    {
        var builder = new StringBuilder();
        foreach (var c in value.ToLowerInvariant())
        {
            builder.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        }

        var segment = builder.ToString().Trim('_');
        return segment.Length == 0 || !char.IsAsciiLetter(segment[0]) ? "app" + segment : segment;
    }

    private static string StripLibraryAffixes(string outputName)
    {
        var name = outputName.EndsWith(".so", StringComparison.Ordinal) ? outputName[..^3] : outputName;
        return name.StartsWith("lib", StringComparison.Ordinal) && name.Length > 3 ? name[3..] : name;
    }

    private static string? GetStripMode(bool? stripLibraries, BuildConfiguration configuration)
    {
        if (stripLibraries == false || (stripLibraries == null && configuration == BuildConfiguration.Debug))
        {
            return null;
        }

        return configuration is BuildConfiguration.Release or BuildConfiguration.Shipping ? "--strip-unneeded" : "--strip-debug";
    }

    private static AndroidPackageFormat? ParseFormat(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "apk" => AndroidPackageFormat.Apk,
        "aab" or "appbundle" or "bundle" => AndroidPackageFormat.AppBundle,
        _ => null
    };
}

/// <summary>
/// A key that signs Android packages.
/// </summary>
public sealed class AndroidSigningKey
{
    /// <summary>
    /// Alias of the debug key.
    /// </summary>
    public const string DebugKeyAlias = "androiddebugkey";

    /// <summary>
    /// Store and key password of the debug keystore. Public knowledge, like the Android SDK's.
    /// </summary>
    public const string DebugKeyPassword = "android";

    public required string KeystorePath { get; init; }
    public string? KeyAlias { get; init; }

    /// <summary>
    /// Keystore password: the password, or <c>env:</c>, <c>file:</c> or <c>pass:</c> specification.
    /// </summary>
    public string? KeystorePassword { get; init; }

    /// <summary>
    /// Key password in the same forms; null uses the keystore password.
    /// </summary>
    public string? KeyPassword { get; init; }

    /// <summary>
    /// Whether this is the shared debug key, which is created when missing.
    /// </summary>
    public required bool IsDebugKey { get; init; }

    /// <summary>
    /// The debug keystore Android tools share: <c>debug.keystore</c> in <c>ANDROID_USER_HOME</c>, or in
    /// <c>~/.android</c>.
    /// </summary>
    public static AndroidSigningKey Debug(Func<string, string?>? getEnvironment = null)
    {
        getEnvironment ??= Environment.GetEnvironmentVariable;
        var androidHome = getEnvironment("ANDROID_USER_HOME");
        if (string.IsNullOrWhiteSpace(androidHome))
        {
            androidHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".android");
        }

        return new AndroidSigningKey
        {
            KeystorePath = Path.Combine(androidHome, "debug.keystore"),
            KeyAlias = DebugKeyAlias,
            KeystorePassword = DebugKeyPassword,
            KeyPassword = DebugKeyPassword,
            IsDebugKey = true
        };
    }

    /// <summary>
    /// Creates the debug keystore, as Android tools do, when this is the debug key and the keystore is missing.
    /// </summary>
    /// <param name="runKeytool">Runs keytool with the given arguments and returns whether it succeeded.</param>
    /// <returns>Whether the keystore exists.</returns>
    public async Task<bool> EnsureDebugKeystoreAsync(Func<IReadOnlyList<string>, Task<bool>> runKeytool)
    {
        if (File.Exists(KeystorePath) || !IsDebugKey)
        {
            return File.Exists(KeystorePath);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(KeystorePath)!);
        var temporary = $"{KeystorePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            if (!await runKeytool(
                [
                    "-genkeypair", "-keystore", temporary, "-storetype", "PKCS12",
                    "-storepass", DebugKeyPassword, "-keypass", DebugKeyPassword,
                    "-alias", DebugKeyAlias, "-keyalg", "RSA", "-keysize", "2048", "-validity", "10000",
                    "-dname", "CN=Android Debug,O=Android,C=US"
                ]))
            {
                return false;
            }

            try
            {
                File.Move(temporary, KeystorePath);
            }
            catch (IOException) when (File.Exists(KeystorePath))
            {
                // Another build created it first; both are debug keys, so use that one.
            }

            return true;
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>
    /// Resolves a password specification: <c>pass:</c> text, <c>env:</c> variable, <c>file:</c> first line, or
    /// the password itself.
    /// </summary>
    /// <exception cref="InvalidOperationException">The variable or file does not exist.</exception>
    public static string ResolvePassword(string specification, Func<string, string?>? getEnvironment = null)
    {
        getEnvironment ??= Environment.GetEnvironmentVariable;
        if (specification.StartsWith("pass:", StringComparison.Ordinal))
        {
            return specification["pass:".Length..];
        }

        if (specification.StartsWith("env:", StringComparison.Ordinal))
        {
            var variable = specification["env:".Length..];
            return getEnvironment(variable) ??
                throw new InvalidOperationException($"The signing password variable '{variable}' is not set.");
        }

        if (specification.StartsWith("file:", StringComparison.Ordinal))
        {
            var path = specification["file:".Length..];
            if (!File.Exists(path))
            {
                throw new InvalidOperationException($"The signing password file '{path}' does not exist.");
            }

            return File.ReadLines(path).FirstOrDefault() ?? "";
        }

        return specification;
    }
}
