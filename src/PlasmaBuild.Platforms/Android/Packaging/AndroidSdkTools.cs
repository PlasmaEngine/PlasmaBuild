// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Security.Cryptography;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// Raised when a required Android SDK, JDK or tool is missing.
/// </summary>
public sealed class AndroidToolNotFoundException(string message) : Exception(message);

/// <summary>
/// The Android SDK tools packaging and deployment use.
/// </summary>
public sealed class AndroidSdkTools
{
    /// <summary>
    /// Oldest build-tools major version: zipalign aligns native libraries for 16 KB pages (<c>-P</c>) from 35 on.
    /// </summary>
    public const int MinimumBuildToolsMajor = 35;

    public required string Root { get; init; }
    public required string BuildToolsDirectory { get; init; }
    public required string PlatformDirectory { get; init; }
    public required string Aapt2 { get; init; }
    public required string Zipalign { get; init; }
    public required string Apksigner { get; init; }
    public required string AndroidJar { get; init; }

    /// <summary>
    /// The Android SDK root: <c>ANDROID_HOME</c>, <c>ANDROID_SDK_ROOT</c>, then the default install folders of
    /// Android Studio. Null when none exists.
    /// </summary>
    public static string? FindSdkRoot(Func<string, string?>? getEnvironment = null)
    {
        getEnvironment ??= Environment.GetEnvironmentVariable;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string?[] candidates =
        [
            getEnvironment("ANDROID_HOME"),
            getEnvironment("ANDROID_SDK_ROOT"),
            OperatingSystem.IsWindows() && localAppData.Length > 0 ? Path.Combine(localAppData, "Android", "Sdk") : null,
            OperatingSystem.IsMacOS() ? Path.Combine(home, "Library", "Android", "sdk") : null,
            OperatingSystem.IsLinux() ? Path.Combine(home, "Android", "Sdk") : null
        ];

        return candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path));
    }

    /// <summary>
    /// Finds adb in an SDK root's <c>platform-tools</c>.
    /// </summary>
    /// <exception cref="AndroidToolNotFoundException">adb is missing.</exception>
    public static string FindAdb(string sdkRoot) => FindTool(Path.Combine(sdkRoot, "platform-tools"), "adb", "Android SDK");

    /// <summary>
    /// Discovers the newest build-tools (at least <see cref="MinimumBuildToolsMajor"/>) and the platform for
    /// <paramref name="targetSdkVersion"/>, or the newest newer one.
    /// </summary>
    /// <exception cref="AndroidToolNotFoundException">A required part of the SDK is missing.</exception>
    public static AndroidSdkTools Discover(string sdkRoot, int targetSdkVersion)
    {
        var buildTools = FindNewestVersionDirectory(Path.Combine(sdkRoot, "build-tools"), "build-tools");
        if (ParseVersion(Path.GetFileName(buildTools)).Major < MinimumBuildToolsMajor)
        {
            throw new AndroidToolNotFoundException(
                $"Android build-tools {MinimumBuildToolsMajor}.0.0 or newer are required, because their zipalign aligns " +
                $"native libraries for 16 KB pages. The newest installed build-tools are '{Path.GetFileName(buildTools)}'. " +
                $"Install them with: sdkmanager \"build-tools;{MinimumBuildToolsMajor}.0.0\"");
        }

        var platform = Path.Combine(sdkRoot, "platforms", $"android-{targetSdkVersion}");
        if (!Directory.Exists(platform))
        {
            var newest = Directory.Exists(Path.Combine(sdkRoot, "platforms"))
                ? Directory.EnumerateDirectories(Path.Combine(sdkRoot, "platforms"))
                    .Where(path => Path.GetFileName(path).StartsWith("android-", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(path => ParseVersion(Path.GetFileName(path)))
                    .FirstOrDefault()
                : null;
            if (newest == null || ParseVersion(Path.GetFileName(newest)).Major < targetSdkVersion)
            {
                throw new AndroidToolNotFoundException(
                    $"The Android platform for API {targetSdkVersion} (or newer) is not installed in '{sdkRoot}'. " +
                    $"Install it with: sdkmanager \"platforms;android-{targetSdkVersion}\"");
            }

            platform = newest;
        }

        var androidJar = Path.Combine(platform, "android.jar");
        if (!File.Exists(androidJar))
        {
            throw new AndroidToolNotFoundException($"The Android platform jar '{androidJar}' is missing. Reinstall the platform.");
        }

        return new AndroidSdkTools
        {
            Root = sdkRoot,
            BuildToolsDirectory = buildTools,
            PlatformDirectory = platform,
            Aapt2 = FindTool(buildTools, "aapt2", "Android build-tools"),
            Zipalign = FindTool(buildTools, "zipalign", "Android build-tools"),
            Apksigner = FindTool(buildTools, "apksigner", "Android build-tools"),
            AndroidJar = androidJar
        };
    }

    internal static string FindTool(string directory, string toolName, string kind)
    {
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".bat", ".cmd", ""] : [""];
        foreach (var extension in extensions)
        {
            var path = Path.Combine(directory, toolName + extension);
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new AndroidToolNotFoundException($"The {kind} tool '{toolName}' was not found in '{directory}'.");
    }

    private static string FindNewestVersionDirectory(string root, string kind)
    {
        var newest = Directory.Exists(root)
            ? Directory.EnumerateDirectories(root).OrderByDescending(path => ParseVersion(Path.GetFileName(path))).FirstOrDefault()
            : null;
        return newest ?? throw new AndroidToolNotFoundException(
            $"No Android {kind} are installed in '{root}'. Install them with: sdkmanager \"build-tools;{MinimumBuildToolsMajor}.0.0\"");
    }

    internal static Version ParseVersion(string name)
    {
        if (name.StartsWith("android-", StringComparison.OrdinalIgnoreCase))
        {
            name = name["android-".Length..];
        }

        var numeric = new string(name.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
        if (Version.TryParse(numeric, out var version))
        {
            return version;
        }

        return int.TryParse(numeric, out var major) ? new Version(major, 0) : new Version(0, 0);
    }
}

/// <summary>
/// The JDK tools Android packaging uses: keytool (debug key), java (bundletool) and jarsigner (App Bundles).
/// </summary>
public sealed class AndroidJdk
{
    public required string Root { get; init; }
    public required string Java { get; init; }
    public required string Keytool { get; init; }
    public required string Jarsigner { get; init; }

    /// <summary>
    /// Finds a JDK: <c>JAVA_HOME</c>, then the runtime bundled with Android Studio.
    /// </summary>
    /// <exception cref="AndroidToolNotFoundException">No JDK was found.</exception>
    public static AndroidJdk Discover(Func<string, string?>? getEnvironment = null)
    {
        getEnvironment ??= Environment.GetEnvironmentVariable;
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string?[] candidates =
        [
            getEnvironment("JAVA_HOME"),
            programFiles.Length > 0 ? Path.Combine(programFiles, "Android", "Android Studio", "jbr") : null,
            "/Applications/Android Studio.app/Contents/jbr/Contents/Home",
            "/opt/android-studio/jbr",
            Path.Combine(home, "android-studio", "jbr")
        ];

        var root = candidates.FirstOrDefault(path =>
            !string.IsNullOrWhiteSpace(path) && File.Exists(Path.Combine(path, "bin", Executable("keytool"))));
        if (root == null)
        {
            throw new AndroidToolNotFoundException(
                "Android packaging needs a JDK (17 or newer) for keytool, jarsigner and bundletool. Set JAVA_HOME to a JDK, " +
                "or install Android Studio.");
        }

        root = root.TrimEnd('\\', '/');
        return new AndroidJdk
        {
            Root = root,
            Java = Path.Combine(root, "bin", Executable("java")),
            Keytool = Path.Combine(root, "bin", Executable("keytool")),
            Jarsigner = Path.Combine(root, "bin", Executable("jarsigner"))
        };
    }

    private static string Executable(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
}

/// <summary>
/// bundletool, which builds App Bundles and installs them on devices. The pinned release is downloaded once and
/// checked against its SHA-256.
/// </summary>
public static class AndroidBundletool
{
    /// <summary>
    /// Pinned bundletool release.
    /// </summary>
    public const string Version = "1.18.3";

    /// <summary>
    /// SHA-256 of the pinned release's jar.
    /// </summary>
    public const string Sha256 = "A099CFA1543F55593BC2ED16A70A7C67FE54B1747BB7301F37FDFD6D91028E29";

    private const string JarName = "bundletool-all-" + Version + ".jar";
    private const string DownloadUrl = "https://github.com/google/bundletool/releases/download/" + Version + "/" + JarName;

    /// <summary>
    /// Where the pinned jar is cached: <c>PlasmaBuild/Tools</c> in the user's local application data.
    /// </summary>
    public static string DefaultJarPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlasmaBuild", "Tools", JarName);

    /// <summary>
    /// The configured jar, or the pinned one (downloaded when missing or corrupt).
    /// </summary>
    /// <exception cref="AndroidToolNotFoundException">The configured jar is missing.</exception>
    /// <exception cref="InvalidDataException">The download did not match <see cref="Sha256"/>.</exception>
    public static async Task<string> EnsureAsync(string? configuredPath, Action<string> log, CancellationToken ct)
    {
        if (configuredPath != null)
        {
            return File.Exists(configuredPath)
                ? configuredPath
                : throw new AndroidToolNotFoundException($"The configured bundletool jar '{configuredPath}' does not exist.");
        }

        var jarPath = DefaultJarPath;
        if (HasPinnedHash(jarPath))
        {
            return jarPath;
        }

        log($"Downloading bundletool {Version} to {jarPath}");
        Directory.CreateDirectory(Path.GetDirectoryName(jarPath)!);
        var partialPath = $"{jarPath}.{Guid.NewGuid():N}.partial";
        try
        {
            using (var client = new HttpClient())
            using (var response = await client.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var target = File.Create(partialPath);
                await source.CopyToAsync(target, ct);
            }

            if (!HasPinnedHash(partialPath))
            {
                throw new InvalidDataException($"The downloaded bundletool {Version} did not match its pinned SHA-256 {Sha256}.");
            }

            File.Move(partialPath, jarPath, overwrite: true);
            return jarPath;
        }
        finally
        {
            if (File.Exists(partialPath))
            {
                File.Delete(partialPath);
            }
        }
    }

    /// <summary>
    /// Whether a file is the pinned bundletool jar.
    /// </summary>
    public static bool HasPinnedHash(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        using var stream = File.OpenRead(path);
        return string.Equals(Convert.ToHexString(SHA256.HashData(stream)), Sha256, StringComparison.OrdinalIgnoreCase);
    }
}
