// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Configuration;

/// <summary>
/// Read-only description of the toolchain a build context uses, for rules that need tool or SDK paths
/// (see <see cref="BuildContext.Toolchain"/>).
/// </summary>
public sealed class ToolchainInfo
{
    private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>();

    public required string Name { get; init; }
    public required string Version { get; init; }
    public required string CompilerPath { get; init; }
    public required string LinkerPath { get; init; }
    public required string ArchiverPath { get; init; }

    /// <summary>
    /// The assembler, or null when the toolchain has none.
    /// </summary>
    public string? AssemblerPath { get; init; }

    public string? SysrootPath { get; init; }

    /// <summary>
    /// Installation root of the platform SDK the toolchain was created from (for example the NDK or Visual Studio).
    /// </summary>
    public string? SdkRoot { get; init; }

    public string? SdkVersion { get; init; }

    /// <summary>
    /// Further SDK paths by name, such as <c>VCToolsInstallDir</c> or <c>WindowsSdkDir</c> for MSVC.
    /// </summary>
    public IReadOnlyDictionary<string, string> SdkPaths { get; init; } = Empty;

    /// <summary>
    /// Environment variables the tools run with.
    /// </summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = Empty;

    /// <summary>
    /// Describes <paramref name="toolchain"/>, created from <paramref name="sdk"/> when known.
    /// </summary>
    public static ToolchainInfo FromToolchain(IToolchain toolchain, SDKInfo? sdk = null) => new()
    {
        Name = toolchain.Name,
        Version = toolchain.Version,
        CompilerPath = toolchain.CompilerPath,
        LinkerPath = toolchain.LinkerPath,
        ArchiverPath = toolchain.ArchiverPath,
        AssemblerPath = toolchain.Assembler?.ToolPath,
        SysrootPath = toolchain.SysrootPath,
        SdkRoot = sdk?.InstallPath,
        SdkVersion = sdk?.Version,
        SdkPaths = sdk == null ? Empty : new Dictionary<string, string>(sdk.AdditionalPaths),
        Environment = new Dictionary<string, string>(toolchain.Environment)
    };
}
