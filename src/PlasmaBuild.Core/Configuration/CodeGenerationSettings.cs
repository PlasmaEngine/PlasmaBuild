// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Configuration;

/// <summary>
/// Runtime checks the compiler instruments code with.
/// </summary>
[Flags]
public enum Sanitizers
{
    None = 0,

    /// <summary>
    /// Out-of-bounds accesses, use after free and other memory errors (AddressSanitizer).
    /// </summary>
    Address = 1,

    /// <summary>
    /// Undefined behaviour such as signed overflow or misaligned access (UndefinedBehaviorSanitizer).
    /// </summary>
    Undefined = 2,

    /// <summary>
    /// Data races (ThreadSanitizer). Cannot be combined with <see cref="Address"/>.
    /// </summary>
    Thread = 4
}

/// <summary>
/// Stage of profile-guided optimization.
/// </summary>
public enum ProfileGuidedOptimization
{
    None,

    /// <summary>
    /// Builds an instrumented binary that records a profile while it runs.
    /// </summary>
    Generate,

    /// <summary>
    /// Optimizes with a recorded profile.
    /// </summary>
    Use
}

/// <summary>
/// The Windows subsystem an executable runs in.
/// </summary>
public enum WindowsSubsystem
{
    /// <summary>
    /// The linker picks it from the entry point: <c>main</c> or <c>wmain</c> runs in a console, <c>WinMain</c> or
    /// <c>wWinMain</c> in a window.
    /// </summary>
    Auto,

    /// <summary>
    /// A console application (<c>/SUBSYSTEM:CONSOLE</c>).
    /// </summary>
    Console,

    /// <summary>
    /// A windowed application without a console (<c>/SUBSYSTEM:WINDOWS</c>). An application whose entry point is
    /// <c>main</c> also needs <c>/ENTRY:mainCRTStartup</c> in its linker flags.
    /// </summary>
    Windows
}

/// <summary>
/// Code generation settings of one target: the options the command builders turn into compiler and linker flags on
/// top of the build configuration.
/// </summary>
/// <remarks>
/// The build-wide settings (<see cref="BuildContext.CodeGeneration"/>, set from the command line) are combined with
/// each target's own settings by <see cref="Rules.TargetRules.GetCodeGenerationSettings"/>.
/// </remarks>
public sealed record CodeGenerationSettings
{
    /// <summary>
    /// Settings that add nothing to the configuration's flags.
    /// </summary>
    public static CodeGenerationSettings Default { get; } = new();

    /// <summary>
    /// Whether every symbol without an explicit export (<c>visibility("default")</c>) is hidden from shared libraries:
    /// <c>-fvisibility=hidden</c> for Clang and GCC. MSVC always hides symbols without <c>dllexport</c>.
    /// </summary>
    public bool HideSymbolsByDefault { get; init; }

    /// <summary>
    /// Sanitizers the code is instrumented with, at compile and link time.
    /// </summary>
    public Sanitizers Sanitizers { get; init; }

    /// <summary>
    /// Whether to optimize across translation units at link time: ThinLTO with Clang, <c>/GL</c> and <c>/LTCG</c>
    /// with MSVC.
    /// </summary>
    public bool LinkTimeOptimization { get; init; }

    /// <summary>
    /// Stage of profile-guided optimization.
    /// </summary>
    public ProfileGuidedOptimization ProfileGuidedOptimization { get; init; }

    /// <summary>
    /// Profile location. For <see cref="ProfileGuidedOptimization.Use"/>, the recorded profile (MSVC <c>.pgd</c>,
    /// merged Clang <c>.profdata</c>, or a GCC profile directory); required. For
    /// <see cref="ProfileGuidedOptimization.Generate"/>, where the instrumented binary writes its profile (MSVC
    /// <c>.pgd</c> file, Clang and GCC directory); optional.
    /// </summary>
    public string? ProfilePath { get; init; }

    /// <summary>
    /// Whether to instrument the code for source-based code coverage (Clang and GCC).
    /// </summary>
    public bool Coverage { get; init; }

    /// <summary>
    /// Whether to build macOS binaries with arm64 and x86_64 slices (see <see cref="Rules.MacTargetSettings.UniversalBinary"/>).
    /// Other platforms ignore it.
    /// </summary>
    public bool UniversalBinary { get; init; }

    /// <summary>
    /// Whether a macOS executable is packaged as an application bundle, which needs the bundle's Frameworks folder
    /// on its rpath (see <see cref="Rules.MacTargetSettings.AppBundle"/>). Other platforms ignore it.
    /// </summary>
    public bool AppBundle { get; init; }

    /// <summary>
    /// The subsystem of a Windows executable (see <see cref="Rules.WindowsTargetSettings.Subsystem"/>).
    /// </summary>
    public WindowsSubsystem WindowsSubsystem { get; init; }

    /// <summary>
    /// Whether the Windows C and C++ runtime is linked statically (see
    /// <see cref="Rules.WindowsTargetSettings.StaticRuntimeLibrary"/>).
    /// </summary>
    public bool StaticRuntimeLibrary { get; init; }

    /// <summary>
    /// WebAssembly settings (see <see cref="Rules.TargetRules.WebAssemblySettings"/>). Other platforms ignore them.
    /// </summary>
    public WebAssemblyCodeGeneration WebAssembly { get; init; } = WebAssemblyCodeGeneration.Default;

    /// <summary>
    /// Problems with the combination of settings, one message each; empty when the settings can be built.
    /// Toolchain-specific limits come from <see cref="Interfaces.IToolCommandBuilder.GetUnsupportedSettings"/>.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Sanitizers.HasFlag(Sanitizers.Address) && Sanitizers.HasFlag(Sanitizers.Thread))
        {
            errors.Add("The address and thread sanitizers cannot be combined; build them separately.");
        }

        if (ProfileGuidedOptimization == ProfileGuidedOptimization.Use && string.IsNullOrWhiteSpace(ProfilePath))
        {
            errors.Add("Profile-guided optimization with a recorded profile needs the profile's path (--pgo use=<path>).");
        }

        if (Coverage && ProfileGuidedOptimization != ProfileGuidedOptimization.None)
        {
            errors.Add("Code coverage and profile-guided optimization both instrument the code and cannot be combined.");
        }

        return errors;
    }
}
