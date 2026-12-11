// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Packaging;

/// <summary>
/// How a target is packaged for its platform (<see cref="TargetRules.Packaging"/>): an installable or deployable
/// package built from the target's binary, its runtime files and its data, by the platform's
/// <see cref="IPlatformPackager"/>.
/// </summary>
/// <remarks>
/// Paths are relative to the project root or absolute. Platform-specific settings live in their own types,
/// reached through <see cref="Get{T}"/>, for example <c>Packaging.Get&lt;AndroidPackageSettings&gt;()</c>.
/// </remarks>
public sealed class PackagingSettings
{
    private readonly Dictionary<Type, object> _platformSettings = [];

    /// <summary>
    /// Whether the target is packaged. Null lets the platform's packager decide: console plugins usually package
    /// every executable, while Android packages only targets that opt in, because most shared libraries are not
    /// apps.
    /// </summary>
    public bool? Enabled { get; set; }

    /// <summary>
    /// Folders of staged data shipped in the package, for example cooked game content. Every file in them is a
    /// packaging input, so adding, changing or removing a data file packages again.
    /// </summary>
    public List<string> DataDirectories { get; } = [];

    /// <summary>
    /// Extra files the packaged program needs at run time, such as shared libraries it loads. Packagers decide
    /// where they go; Android puts shared libraries next to the target's native library.
    /// </summary>
    public List<string> RuntimeFiles { get; } = [];

    /// <summary>
    /// Store or system identifier of the application, for example an Android application id. Null uses the
    /// packager's default.
    /// </summary>
    public string? ApplicationId { get; set; }

    /// <summary>
    /// Name shown to users. Null uses the target name.
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>
    /// Version shown to users, for example <c>1.4.2</c>. Null uses <c>1.0</c>.
    /// </summary>
    public string? Version { get; set; }

    /// <summary>
    /// Build number that orders releases for stores and installers (Android's <c>versionCode</c>). Null uses 1.
    /// </summary>
    public int? VersionCode { get; set; }

    /// <summary>
    /// Directory the package is written to. Null uses the target's output directory.
    /// </summary>
    public string? OutputDirectory { get; set; }

    /// <summary>
    /// Platform-specific settings of type <typeparamref name="T"/>, created on first use.
    /// </summary>
    public T Get<T>() where T : class, new()
    {
        lock (_platformSettings)
        {
            if (!_platformSettings.TryGetValue(typeof(T), out var settings))
            {
                settings = new T();
                _platformSettings.Add(typeof(T), settings);
            }

            return (T)settings;
        }
    }

    /// <summary>
    /// Platform-specific settings of type <typeparamref name="T"/>, if a rule created them.
    /// </summary>
    public bool TryGet<T>(out T settings) where T : class
    {
        lock (_platformSettings)
        {
            if (_platformSettings.TryGetValue(typeof(T), out var value))
            {
                settings = (T)value;
                return true;
            }
        }

        settings = null!;
        return false;
    }
}
