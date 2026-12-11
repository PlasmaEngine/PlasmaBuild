// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Packaging;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// Android package format.
/// </summary>
public enum AndroidPackageFormat
{
    /// <summary>
    /// An installable APK, signed with apksigner.
    /// </summary>
    Apk,

    /// <summary>
    /// An Android App Bundle (AAB) for Google Play, built with bundletool and signed with jarsigner.
    /// </summary>
    AppBundle
}

/// <summary>
/// Android packaging settings of a target, reached from a rule as
/// <c>Packaging.Get&lt;AndroidPackageSettings&gt;()</c>. Creating them opts the target into Android packaging
/// unless <see cref="PackagingSettings.Enabled"/> is false. The target must be a shared library: Android loads
/// the app's native code from it.
/// </summary>
/// <remarks>
/// The package also uses the common settings: <see cref="PackagingSettings.ApplicationId"/> (the application id,
/// default <c>com.example.&lt;target&gt;</c>), <see cref="PackagingSettings.DisplayName"/>,
/// <see cref="PackagingSettings.Version"/>, <see cref="PackagingSettings.VersionCode"/>,
/// <see cref="PackagingSettings.DataDirectories"/> (packaged under <c>assets/</c>) and
/// <see cref="PackagingSettings.RuntimeFiles"/> (shared libraries next to the target's library, other files under
/// <c>assets/</c>). Signing settings can be overridden by the environment variables in
/// <see cref="AndroidPackageEnvironment"/>, so CI can sign release packages without secrets in rule files.
/// </remarks>
public sealed class AndroidPackageSettings
{
    /// <summary>
    /// The activity of a native app without Java code.
    /// </summary>
    public const string NativeActivity = "android.app.NativeActivity";

    /// <summary>
    /// Default API level the app targets.
    /// </summary>
    public const int DefaultTargetSdkVersion = 36;

    /// <summary>
    /// Package format. Null builds an App Bundle for Shipping and an APK otherwise.
    /// </summary>
    public AndroidPackageFormat? Format { get; set; }

    /// <summary>
    /// <c>AndroidManifest.xml</c> template. <c>${NAME}</c> placeholders are replaced (see
    /// <see cref="AndroidManifestWriter"/>). Null uses a manifest for a <see cref="NativeActivity"/> app.
    /// </summary>
    public string? ManifestTemplate { get; set; }

    /// <summary>
    /// Android resource folder (<c>res/</c>) compiled into the package. Placeholders in <c>values*/*.xml</c>
    /// are replaced like the manifest's. Null packages no resources.
    /// </summary>
    public string? ResourceDirectory { get; set; }

    /// <summary>
    /// Activity started by <c>plasmabuild run</c>, and named in the default manifest. Null uses
    /// <see cref="NativeActivity"/>. Java or Kotlin code for another activity is not compiled by PlasmaBuild.
    /// </summary>
    public string? ActivityName { get; set; }

    /// <summary>
    /// <c>android:screenOrientation</c> of the default manifest's activity, for example <c>landscape</c>. Null
    /// leaves it unspecified.
    /// </summary>
    public string? Orientation { get; set; }

    /// <summary>
    /// Lowest Android API level the app installs on. Null uses the API level native code is compiled for: the target's
    /// <see cref="PlasmaBuild.Core.Rules.TargetRules.AndroidMinSdkVersion"/>, or <see cref="AndroidNdkToolchain.DefaultApiLevel"/>.
    /// </summary>
    public int? MinSdkVersion { get; set; }

    /// <summary>
    /// API level the app targets. The Android SDK must have this platform, or a newer one, installed.
    /// </summary>
    public int TargetSdkVersion { get; set; } = DefaultTargetSdkVersion;

    /// <summary>
    /// Whether the app is debuggable. Null makes every configuration except Shipping debuggable.
    /// </summary>
    public bool? Debuggable { get; set; }

    /// <summary>
    /// Name of the native library the activity loads (<c>android.app.lib_name</c>), without <c>lib</c> and
    /// <c>.so</c>. The target's library is packaged as <c>lib&lt;name&gt;.so</c>. Null uses the target's output name.
    /// </summary>
    public string? NativeLibraryName { get; set; }

    /// <summary>
    /// Whether every shared library in the target's output directory is packaged, for example engine libraries
    /// built by other targets that the app loads.
    /// </summary>
    public bool IncludeOutputDirectoryLibraries { get; set; }

    /// <summary>
    /// Whether packaged native libraries are stripped with the NDK's llvm-strip (the built libraries keep their
    /// symbols). Null strips debug information in Development and all unneeded symbols in Release and Shipping.
    /// </summary>
    public bool? StripLibraries { get; set; }

    /// <summary>
    /// Extra <c>${NAME}</c> values for the manifest template and value resources.
    /// </summary>
    public Dictionary<string, string> TemplateValues { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Release keystore. Null signs with the debug key (created on first use), which only Debug, Development
    /// and Release APKs may use; App Bundles and Shipping packages need a release key.
    /// </summary>
    public string? KeystorePath { get; set; }

    /// <summary>
    /// Alias of the release key in the keystore. Required for App Bundles.
    /// </summary>
    public string? KeyAlias { get; set; }

    /// <summary>
    /// Keystore password as <c>env:VARIABLE</c> or <c>file:path</c> (or <c>pass:password</c>, which should
    /// never be committed). Prefer <see cref="AndroidPackageEnvironment.KeystorePassword"/> in CI.
    /// </summary>
    public string? KeystorePassword { get; set; }

    /// <summary>
    /// Key password in the same forms as <see cref="KeystorePassword"/>. Null uses the keystore password.
    /// </summary>
    public string? KeyPassword { get; set; }

    /// <summary>
    /// bundletool jar used for App Bundles. Null downloads the pinned release
    /// (<see cref="AndroidBundletool.Version"/>) once and checks its SHA-256.
    /// </summary>
    public string? BundletoolPath { get; set; }
}

/// <summary>
/// Environment variables that override <see cref="AndroidPackageSettings"/>, for CI.
/// </summary>
public static class AndroidPackageEnvironment
{
    /// <summary>
    /// Release keystore path; overrides <see cref="AndroidPackageSettings.KeystorePath"/>.
    /// </summary>
    public const string Keystore = "PLASMABUILD_ANDROID_KEYSTORE";

    /// <summary>
    /// Release key alias; overrides <see cref="AndroidPackageSettings.KeyAlias"/>.
    /// </summary>
    public const string KeyAlias = "PLASMABUILD_ANDROID_KEY_ALIAS";

    /// <summary>
    /// Keystore password (the password itself, or <c>env:</c>, <c>file:</c> or <c>pass:</c>); overrides
    /// <see cref="AndroidPackageSettings.KeystorePassword"/>.
    /// </summary>
    public const string KeystorePassword = "PLASMABUILD_ANDROID_KEYSTORE_PASS";

    /// <summary>
    /// Key password in the same forms; overrides <see cref="AndroidPackageSettings.KeyPassword"/>.
    /// </summary>
    public const string KeyPassword = "PLASMABUILD_ANDROID_KEY_PASS";

    /// <summary>
    /// bundletool jar; overrides <see cref="AndroidPackageSettings.BundletoolPath"/>.
    /// </summary>
    public const string Bundletool = "PLASMABUILD_ANDROID_BUNDLETOOL";

    /// <summary>
    /// Package format, <c>apk</c> or <c>aab</c>; overrides <see cref="AndroidPackageSettings.Format"/>.
    /// </summary>
    public const string Format = "PLASMABUILD_ANDROID_PACKAGE_FORMAT";
}
