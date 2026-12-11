// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Base class for target definitions. Inherit from this class in your .target.cs files.
/// Inspired by Unreal Engine's TargetRules pattern.
/// </summary>
public abstract partial class TargetRules
{
    /// <summary>
    /// The build context for this target.
    /// </summary>
    protected BuildContext Context { get; }

    /// <summary>
    /// Platform this target was instantiated for.
    /// </summary>
    public TargetPlatform Platform => Context.Platform;
    
    /// <summary>
    /// Name of the target.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Path to the .target.cs rule file that created this target.
    /// </summary>
    public string? RuleFilePath { get; internal set; }
    
    /// <summary>
    /// Type of target (Executable, Library, etc.).
    /// </summary>
    public TargetType Type { get; set; } = TargetType.Executable;
    
    /// <summary>
    /// Platforms this target can be built for. Defaults to every registered platform that is
    /// supported by default; platform plugins such as consoles usually require an explicit opt-in.
    /// </summary>
    public List<TargetPlatform> SupportedPlatforms { get; } = PlatformRegistry.Platforms
        .Where(descriptor => descriptor.IsSupportedByDefault)
        .Select(descriptor => descriptor.Platform)
        .ToList();
    
    /// <summary>
    /// The launch module (entry point module for executables).
    /// </summary>
    public string? LaunchModuleName { get; set; }
    
    /// <summary>
    /// Additional modules to include in the build.
    /// </summary>
    public List<string> ExtraModules { get; } = [];

    /// <summary>
    /// Runtime-only modules that should be built with this target without becoming
    /// compile or link dependencies of the target's modules, and files staged next to its output
    /// (<see cref="RuntimeDependencyList.AddFile"/>).
    /// </summary>
    public RuntimeDependencyList RuntimeDependencies { get; } = [];

    /// <summary>
    /// Other targets that must be built before this target, without becoming
    /// workspace configurations, module dependencies, or linker inputs.
    /// </summary>
    public List<string> TargetDependencies { get; } = [];

    /// <summary>
    /// Other targets that should be built before this target when they exist and
    /// are enabled. Missing or disabled optional dependencies are skipped.
    /// </summary>
    public List<string> OptionalTargetDependencies { get; } = [];

    /// <summary>
    /// Child executable targets that are part of this target's runtime. These
    /// targets are visible to workspace generators and are built before this
    /// target when they support the active build platform.
    /// </summary>
    public List<string> RuntimeTargets { get; } = [];

    /// <summary>
    /// Whether this target can be built in the current environment.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Optional explanation shown when an enabled target depends on a disabled target.
    /// </summary>
    public string? DisabledReason { get; set; }
    
    /// <summary>
    /// Link type for this target. A monolithic target (see <see cref="IsMonolithic"/>) compiles the modules of
    /// all its library dependencies (<see cref="TargetDependencies"/> and enabled
    /// <see cref="OptionalTargetDependencies"/>) into itself instead of linking those libraries, and the
    /// libraries are not built.
    /// </summary>
    public LinkType LinkType { get; set; } = LinkType.Default;

    /// <summary>
    /// Whether this target is linked monolithically: <see cref="LinkType"/> is <see cref="LinkType.Monolithic"/>,
    /// or it is left at <see cref="LinkType.Default"/>, the target is an executable and the build context is
    /// monolithic (a platform that requires single binaries, or <c>plasmabuild build --monolithic</c>).
    /// </summary>
    public bool IsMonolithic => LinkType == LinkType.Monolithic ||
        (LinkType == LinkType.Default && Type == TargetType.Executable && Context.LinkType == LinkType.Monolithic);

    /// <summary>
    /// For a shared library that is loaded at runtime by a monolithic executable (a plugin): the name of that executable
    /// target. The library then imports every exported module the executable compiles through the executable's import
    /// library, instead of importing them from its library target dependencies, which a monolithic build doesn't build.
    /// The executable is built first. Ignored while the executable isn't monolithic.
    /// </summary>
    public string? HostExecutable { get; set; }
    
    /// <summary>
    /// Whether to use unity builds for this target.
    /// </summary>
    public bool UseUnityBuild { get; set; } = true;
    
    /// <summary>
    /// Whether to use adaptive unity build. Direct builds compile Git-modified,
    /// staged and untracked sources separately from unity batches.
    /// </summary>
    public bool UseAdaptiveUnityBuild { get; set; } = true;
    
    /// <summary>
    /// Whether to use precompiled headers.
    /// </summary>
    public bool UsePCHFiles { get; set; } = true;
    
    /// <summary>
    /// Whether to use incremental linking. Release and Shipping always link non-incrementally.
    /// </summary>
    public bool UseIncrementalLinking { get; set; } = true;
    
    /// <summary>
    /// Global preprocessor definitions applied to all modules.
    /// </summary>
    public List<string> GlobalDefinitions { get; } = [];
    
    /// <summary>
    /// Pre-build steps to execute before compilation.
    /// </summary>
    public List<BuildStep> PreBuildSteps { get; } = [];
    
    /// <summary>
    /// Post-build steps to execute after compilation.
    /// </summary>
    public List<BuildStep> PostBuildSteps { get; } = [];
    
    /// <summary>
    /// Output name override (without extension).
    /// </summary>
    public string? OutputName { get; set; }
    
    /// <summary>
    /// Output directory override.
    /// </summary>
    public string? OutputDirectory { get; set; }
    
    /// <summary>
    /// Default C++ standard for all modules.
    /// </summary>
    public CppStandard DefaultCppStandard { get; set; } = CppStandard.Cpp20;
    
    /// <summary>
    /// Default warning level for all modules.
    /// </summary>
    public WarningLevel DefaultWarningLevel { get; set; } = WarningLevel.Level4;
    
    /// <summary>
    /// Whether to treat warnings as errors by default.
    /// </summary>
    public bool DefaultTreatWarningsAsErrors { get; set; } = false;
    
    /// <summary>
    /// Whether the target opts into the experimental distributed-build pipeline.
    /// Remote action execution is not implemented by the CLI yet.
    /// </summary>
    public bool EnableDistributedBuild { get; set; } = false;
    
    /// <summary>
    /// Maximum number of parallel compilation jobs.
    /// </summary>
    public int? MaxParallelActions { get; set; }
    
    /// <summary>
    /// Whether to enable link-time optimization.
    /// </summary>
    public bool EnableLTO { get; set; } = false;
    
    /// <summary>
    /// Whether to generate debug symbols.
    /// </summary>
    public bool GenerateDebugInfo { get; set; } = true;

    /// <summary>
    /// Whether the platform plugin's defaults (for example console packaging steps) are applied to this
    /// target. Set to false in the constructor to opt out.
    /// </summary>
    public bool UsePlatformDefaults { get; set; } = true;

    /// <summary>
    /// How the platform's packager packages this target (for example into an Android APK), after it is linked.
    /// </summary>
    public global::PlasmaBuild.Core.Packaging.PackagingSettings Packaging { get; } = new();

    protected TargetRules(BuildContext context)
    {
        Context = context;
        Name = GetType().Name.Replace("Target", "");
    }
    
    /// <summary>
    /// Override to add platform-specific configuration.
    /// </summary>
    protected void ConfigureForPlatform(TargetPlatform platform, Action configuration)
    {
        if (Context.Platform == platform)
        {
            configuration();
        }
    }
    
    /// <summary>
    /// Whether the platform being built is the named platform or belongs to the named platform
    /// group (for example <c>Console</c>).
    /// </summary>
    protected bool IsPlatformInGroup(string platformOrGroup) =>
        PlatformRegistry.IsInGroup(Context.Platform, platformOrGroup);

    /// <summary>
    /// Runs <paramref name="configuration"/> when the platform being built belongs to a platform group.
    /// </summary>
    protected void ConfigureForPlatformGroup(string platformOrGroup, Action configuration)
    {
        if (IsPlatformInGroup(platformOrGroup))
        {
            configuration();
        }
    }

    /// <summary>
    /// Override to add configuration-specific settings.
    /// </summary>
    protected void ConfigureForConfiguration(BuildConfiguration config, Action configuration)
    {
        if (Context.Configuration == config)
        {
            configuration();
        }
    }
}

/// <summary>
/// Represents a build step command.
/// </summary>
public sealed class BuildStep
{
    public required string Description { get; init; }
    public required string Command { get; init; }
    public Func<BuildStepContext, CancellationToken, Task<BuildStepResult>>? ManagedAction { get; init; }
    public string? WorkingDirectory { get; init; }
    /// <summary>
    /// Files consumed by the step. When outputs are declared, a newer input makes
    /// the step execute again.
    /// </summary>
    public List<string> Inputs { get; init; } = [];
    /// <summary>
    /// Files produced by the step. Steps without outputs are always executed.
    /// </summary>
    public List<string> Outputs { get; init; } = [];
    public Dictionary<string, string> Environment { get; init; } = [];
    public bool ContinueOnError { get; init; } = false;
}

public sealed class BuildStepContext
{
    public required string WorkingDirectory { get; init; }
    public required IReadOnlyDictionary<string, string> Environment { get; init; }
}

public sealed class BuildStepResult
{
    public required bool Success { get; init; }
    public string StandardOutput { get; init; } = string.Empty;
    public string StandardError { get; init; } = string.Empty;
    public int ExitCode { get; init; } = 0;

    public static BuildStepResult Succeeded(string standardOutput = "") => new()
    {
        Success = true,
        StandardOutput = standardOutput,
        ExitCode = 0
    };

    public static BuildStepResult Failed(string standardError, int exitCode = 1) => new()
    {
        Success = false,
        StandardError = standardError,
        ExitCode = exitCode
    };
}
