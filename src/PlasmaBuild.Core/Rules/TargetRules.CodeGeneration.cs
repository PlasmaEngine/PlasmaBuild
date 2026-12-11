// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Rules;

public abstract partial class TargetRules
{
    /// <summary>
    /// Whether symbols without an explicit export are hidden from the shared libraries built for this target
    /// (<c>-fvisibility=hidden</c> on Clang and GCC). Off by default because third-party code often relies on default
    /// visibility; a module can turn it back off with <c>-fvisibility=default</c> in its compiler flags.
    /// </summary>
    public bool HideSymbolsByDefault { get; set; }

    /// <summary>
    /// Sanitizers this target is always built with. <c>plasmabuild build --sanitize</c> adds to them.
    /// </summary>
    public Sanitizers Sanitizers { get; set; }

    /// <summary>
    /// Stage of profile-guided optimization this target is built for, unless <c>plasmabuild build --pgo</c> chooses
    /// one for the build.
    /// </summary>
    public ProfileGuidedOptimization ProfileGuidedOptimization { get; set; }

    /// <summary>
    /// Profile location for <see cref="ProfileGuidedOptimization"/>, relative to the project root (see
    /// <see cref="CodeGenerationSettings.ProfilePath"/>).
    /// </summary>
    public string? ProfileGuidedOptimizationProfile { get; set; }

    /// <summary>
    /// Whether this target is always instrumented for code coverage. <c>plasmabuild build --coverage</c> turns it on
    /// for every target.
    /// </summary>
    public bool EnableCoverage { get; set; }

    /// <summary>
    /// The code generation settings the command builders apply to this target: the target's own settings combined
    /// with the build-wide settings of the <see cref="BuildContext"/>. Build-wide sanitizers, link-time optimization
    /// and coverage add to the target's; a build-wide profile-guided optimization stage replaces the target's.
    /// </summary>
    public CodeGenerationSettings GetCodeGenerationSettings()
    {
        var build = Context.CodeGeneration;
        var (profileGuidedOptimization, profilePath) = build.ProfileGuidedOptimization != ProfileGuidedOptimization.None
            ? (build.ProfileGuidedOptimization, build.ProfilePath)
            : (ProfileGuidedOptimization, ProfileGuidedOptimizationProfile);

        return build with
        {
            HideSymbolsByDefault = HideSymbolsByDefault || build.HideSymbolsByDefault,
            Sanitizers = Sanitizers | build.Sanitizers,
            LinkTimeOptimization = EnableLTO || build.LinkTimeOptimization ||
                (Context.Platform == TargetPlatform.WebAssembly && Context.Configuration == BuildConfiguration.Shipping &&
                 WebAssemblySettings.ShippingLinkTimeOptimization),
            ProfileGuidedOptimization = profileGuidedOptimization,
            ProfilePath = string.IsNullOrWhiteSpace(profilePath) ? null : Path.GetFullPath(profilePath, Context.ProjectRoot),
            Coverage = EnableCoverage || build.Coverage,
            UniversalBinary = MacSettings.UniversalBinary || build.UniversalBinary,
            AppBundle = MacSettings.AppBundle && Type == TargetType.Executable,
            WindowsSubsystem = WindowsSettings.Subsystem,
            StaticRuntimeLibrary = WindowsSettings.StaticRuntimeLibrary,
            WebAssembly = WebAssemblySettings.ToCodeGeneration(Context.ProjectRoot)
        };
    }
}
