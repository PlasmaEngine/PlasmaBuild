// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Globalization;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// Writes <c>AndroidManifest.xml</c> from a template, and substitutes the same values in value resources.
/// </summary>
/// <remarks>
/// Templates use <c>${NAME}</c> placeholders: <c>PACKAGE_NAME</c>, <c>VERSION_CODE</c>, <c>VERSION_NAME</c>,
/// <c>MIN_SDK_VERSION</c>, <c>TARGET_SDK_VERSION</c>, <c>DEBUGGABLE</c>, <c>EXTRACT_NATIVE_LIBS</c>,
/// <c>ORIENTATION</c> (<c>unspecified</c> when not set), <c>APP_LABEL</c>, <c>ACTIVITY_NAME</c>,
/// <c>TARGET_NAME</c> (the native library name) and the keys of
/// <see cref="AndroidPackageSettings.TemplateValues"/>.
/// </remarks>
public static class AndroidManifestWriter
{
    /// <summary>
    /// The manifest used without a template: a <see cref="AndroidPackageSettings.NativeActivity"/> app without
    /// Java code that launches from the home screen.
    /// </summary>
    public const string DefaultTemplate = """
        <?xml version="1.0" encoding="utf-8"?>
        <manifest xmlns:android="http://schemas.android.com/apk/res/android"
                  package="${PACKAGE_NAME}"
                  android:versionCode="${VERSION_CODE}"
                  android:versionName="${VERSION_NAME}">

          <uses-sdk android:minSdkVersion="${MIN_SDK_VERSION}"
                    android:targetSdkVersion="${TARGET_SDK_VERSION}" />

          <application android:label="${APP_LABEL}"
                       android:hasCode="false"
                       android:debuggable="${DEBUGGABLE}"
                       android:extractNativeLibs="${EXTRACT_NATIVE_LIBS}">
            <activity android:name="${ACTIVITY_NAME}"
                      android:exported="true"
                      android:label="${APP_LABEL}"
                      android:screenOrientation="${ORIENTATION}"
                      android:configChanges="orientation|keyboardHidden|keyboard|screenSize|screenLayout|smallestScreenSize|density|uiMode|navigation">
              <meta-data android:name="android.app.lib_name"
                         android:value="${TARGET_NAME}" />
              <intent-filter>
                <action android:name="android.intent.action.MAIN" />
                <category android:name="android.intent.category.LAUNCHER" />
              </intent-filter>
            </activity>
          </application>

        </manifest>

        """;

    /// <summary>
    /// The placeholder values for a package.
    /// </summary>
    public static IReadOnlyDictionary<string, string> GetTemplateValues(AndroidPackageOptions options)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PACKAGE_NAME"] = options.PackageName,
            ["VERSION_CODE"] = options.VersionCode.ToString(CultureInfo.InvariantCulture),
            ["VERSION_NAME"] = options.VersionName,
            ["MIN_SDK_VERSION"] = options.MinSdkVersion.ToString(CultureInfo.InvariantCulture),
            ["TARGET_SDK_VERSION"] = options.TargetSdkVersion.ToString(CultureInfo.InvariantCulture),
            ["DEBUGGABLE"] = options.Debuggable ? "true" : "false",
            ["EXTRACT_NATIVE_LIBS"] = options.ExtractNativeLibs ? "true" : "false",
            ["ORIENTATION"] = options.Orientation ?? "unspecified",
            ["APP_LABEL"] = options.AppLabel,
            ["ACTIVITY_NAME"] = options.ActivityName,
            ["TARGET_NAME"] = options.NativeLibraryName
        };

        foreach (var (key, value) in options.TemplateValues)
        {
            values[key] = value;
        }

        return values;
    }

    /// <summary>
    /// The manifest text for a package: its template (or <see cref="DefaultTemplate"/>) with placeholders replaced
    /// by XML-escaped values.
    /// </summary>
    /// <exception cref="FileNotFoundException">The configured template does not exist.</exception>
    public static string CreateManifest(AndroidPackageOptions options)
    {
        string template;
        if (options.ManifestTemplate == null)
        {
            template = DefaultTemplate;
        }
        else if (File.Exists(options.ManifestTemplate))
        {
            template = File.ReadAllText(options.ManifestTemplate);
        }
        else
        {
            throw new FileNotFoundException($"The Android manifest template '{options.ManifestTemplate}' does not exist.",
                options.ManifestTemplate);
        }

        return ApplyTemplate(template, GetTemplateValues(options), EscapeXml);
    }

    /// <summary>
    /// Replaces placeholders in a value resource file (<c>res/values*/*.xml</c>), escaping values for string
    /// resources.
    /// </summary>
    public static string ApplyToValueResource(string text, AndroidPackageOptions options) =>
        ApplyTemplate(text, GetTemplateValues(options), EscapeStringResource);

    /// <summary>
    /// Replaces each <c>${KEY}</c> with its escaped value.
    /// </summary>
    public static string ApplyTemplate(string text, IReadOnlyDictionary<string, string> values, Func<string, string> escape)
    {
        foreach (var (key, value) in values)
        {
            text = text.Replace("${" + key + "}", escape(value), StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>
    /// Escapes a value for an XML attribute or text.
    /// </summary>
    public static string EscapeXml(string value) => value
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&apos;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>
    /// Escapes a value for an Android string resource: backslashes, quotes, new lines and a leading <c>@</c> or
    /// <c>?</c> have meanings of their own there, on top of XML escaping.
    /// </summary>
    public static string EscapeStringResource(string value)
    {
        var escaped = value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
        if (escaped.StartsWith('@') || escaped.StartsWith('?'))
        {
            escaped = "\\" + escaped;
        }

        return EscapeXml(escaped);
    }
}
