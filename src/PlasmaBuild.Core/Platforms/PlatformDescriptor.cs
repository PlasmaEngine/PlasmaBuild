// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Platforms;

/// <summary>
/// Describes a target platform known to PlasmaBuild, either built in or provided by a platform plugin.
/// </summary>
public sealed class PlatformDescriptor
{
    /// <summary>
    /// Platform identifier.
    /// </summary>
    public required TargetPlatform Platform { get; init; }

    /// <summary>
    /// Human-readable name. Defaults to the platform identifier.
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Architecture used when none is specified on the command line.
    /// </summary>
    public TargetArchitecture DefaultArchitecture { get; init; } = TargetArchitecture.X64;

    /// <summary>
    /// Architectures this platform can target.
    /// </summary>
    public IReadOnlyList<TargetArchitecture> SupportedArchitectures { get; init; } = [TargetArchitecture.X64];

    /// <summary>
    /// Groups this platform belongs to (for example <c>Console</c> or <c>Microsoft</c>). Rules can
    /// branch on groups without naming individual platforms, and source folders named
    /// <c>Platforms/&lt;Group&gt;</c> are compiled for every platform in the group.
    /// </summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    /// <summary>
    /// Whether targets support this platform unless they opt out. Plugin platforms usually
    /// require targets to opt in explicitly.
    /// </summary>
    public bool IsSupportedByDefault { get; init; } = true;

    /// <summary>
    /// Link model of builds for this platform (<see cref="Configuration.BuildContext.LinkType"/>). Platforms
    /// that can't load the engine's shared libraries at runtime use <see cref="LinkType.Monolithic"/>.
    /// </summary>
    public LinkType DefaultLinkType { get; init; } = LinkType.Default;

    /// <summary>
    /// Whether the platform can build shared library targets and modular (shared library) links. Platforms that
    /// link everything into one binary, such as WebAssembly, reject them with a diagnostic.
    /// </summary>
    public bool SupportsSharedLibraries { get; init; } = true;

    /// <summary>
    /// Visual Studio project platform name (for example <c>x64</c> or a vendor MSBuild platform).
    /// When null, built-in platforms use the generator's own mapping and plugin platforms use <c>x64</c>
    /// launcher projects (build only, without vendor deploy or debugging).
    /// </summary>
    public string? VisualStudioPlatform { get; init; }

    /// <summary>
    /// Extra MSBuild properties written to generated Visual Studio launcher projects for each
    /// configuration. <c>{Configuration}</c> and <c>{OutputDirectory}</c> (the solution-relative
    /// binaries folder with a trailing backslash) are replaced in values.
    /// </summary>
    public IReadOnlyDictionary<string, string> VisualStudioProperties { get; init; } =
        new Dictionary<string, string>();

    /// <summary>
    /// File extension of executables, used by project generators. Null means none.
    /// </summary>
    public string? ExecutableExtension { get; init; }

    /// <summary>
    /// File extension of shared libraries, used by project generators. Null means none.
    /// </summary>
    public string? SharedLibraryExtension { get; init; }

    /// <summary>
    /// File extension of static libraries, used by project generators. Null means none.
    /// </summary>
    public string? StaticLibraryExtension { get; init; }

    /// <summary>
    /// Identifier of the plugin that registered the platform, or null for built-in platforms.
    /// </summary>
    public string? PluginId { get; internal set; }

    /// <summary>
    /// Gets the display name, falling back to the platform identifier.
    /// </summary>
    public string GetDisplayName() => DisplayName ?? Platform.Name;

    /// <summary>
    /// Whether the platform belongs to the given group (case-insensitive).
    /// </summary>
    public bool IsInGroup(string group) =>
        Groups.Contains(group, StringComparer.OrdinalIgnoreCase);
}
