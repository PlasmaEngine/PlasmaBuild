// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Configuration;

/// <summary>
/// Represents the current build context with platform, architecture, and configuration.
/// </summary>
public sealed partial class BuildContext
{
    public required TargetPlatform Platform { get; init; }
    public required TargetArchitecture Architecture { get; init; }
    public required BuildConfiguration Configuration { get; init; }
    public required string ProjectRoot { get; init; }
    public required string OutputDirectory { get; init; }
    public required string IntermediateDirectory { get; init; }
    
    /// <summary>
    /// Additional global definitions applied to all modules.
    /// </summary>
    public List<string> GlobalDefinitions { get; init; } = [];
    
    /// <summary>
    /// Number of parallel jobs for compilation.
    /// </summary>
    public int ParallelJobs { get; init; } = Environment.ProcessorCount;
    
    /// <summary>
    /// Whether to use unity builds.
    /// </summary>
    public bool UseUnityBuild { get; init; } = true;
    
    /// <summary>
    /// Whether to use precompiled headers.
    /// </summary>
    public bool UsePCH { get; init; } = true;
    
    /// <summary>
    /// Whether to use incremental linking.
    /// </summary>
    public bool UseIncrementalLinking { get; init; } = true;
    
    /// <summary>
    /// Whether distributed build is enabled.
    /// </summary>
    public bool UseDistributedBuild { get; init; } = false;
    
    /// <summary>
    /// PlasmaBuildNet coordinator address for distributed builds.
    /// </summary>
    public string? CoordinatorAddress { get; init; }

    /// <summary>
    /// Build-wide code generation settings, such as sanitizers or link-time optimization requested on the command
    /// line. Every target combines them with its own settings.
    /// </summary>
    public CodeGenerationSettings CodeGeneration { get; init; } = CodeGenerationSettings.Default;

    /// <summary>
    /// Link model of the build. <see cref="LinkType.Monolithic"/> means executables are built as single
    /// binaries (see <see cref="Rules.TargetRules.IsMonolithic"/>), so module rules can leave out shared-library
    /// definitions such as export/import macros. Unless set explicitly, it is the platform's
    /// <see cref="Platforms.PlatformDescriptor.DefaultLinkType"/>.
    /// </summary>
    public LinkType LinkType
    {
        get => _linkType ?? Platforms.PlatformRegistry.Get(Platform)?.DefaultLinkType ?? LinkType.Default;
        init => _linkType = value;
    }

    private readonly LinkType? _linkType;

    /// <summary>
    /// Gets a string identifier for this build context.
    /// </summary>
    public string GetContextId() => $"{Platform}-{Architecture}-{Configuration}";
}
