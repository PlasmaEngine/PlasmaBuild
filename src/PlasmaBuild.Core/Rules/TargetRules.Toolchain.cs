// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

public abstract partial class TargetRules
{
    private int? _androidMinSdkVersion;

    /// <summary>
    /// The minimum Android API level (<c>minSdkVersion</c>) native code is compiled and linked for, or null for the
    /// Android toolchain's default. The level of the target being built applies to every target built with it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The level is less than 1.</exception>
    public int? AndroidMinSdkVersion
    {
        get => _androidMinSdkVersion;
        set
        {
            if (value is < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(AndroidMinSdkVersion), value,
                    $"Target '{Name}': the Android API level must be 1 or greater.");
            }

            _androidMinSdkVersion = value;
        }
    }

    /// <summary>
    /// Whether a shared library target records its file name as its <c>SONAME</c> on Linux, FreeBSD and Android, so
    /// dependents find it by name through their rpath. Turn it off for a library that sets its own <c>SONAME</c>.
    /// </summary>
    public bool WriteSoname { get; set; } = true;
}
