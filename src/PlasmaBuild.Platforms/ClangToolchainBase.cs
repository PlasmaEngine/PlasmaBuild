// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Platforms;

/// <summary>
/// Settings for a <see cref="ClangToolchainBase"/>.
/// </summary>
public sealed class ClangToolchainSettings
{
    public required TargetPlatform Platform { get; init; }
    public required TargetArchitecture Architecture { get; init; }
    public required string Name { get; init; }
    public required string Version { get; init; }
    public required string CompilerPath { get; init; }
    public required string LinkerPath { get; init; }
    public required string ArchiverPath { get; init; }
    public required ClangCommandBuilder CommandBuilder { get; init; }
    public string? SysrootPath { get; init; }
    public string ObjectFileExtension { get; init; } = ".o";
    public string StaticLibraryExtension { get; init; } = ".a";
    public string SharedLibraryExtension { get; init; } = ".so";
    public string ExecutableExtension { get; init; } = "";
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// Base class for Clang-based cross-compiling toolchains, such as console SDK toolchains provided by
/// platform plugins. All tool arguments come from the <see cref="ClangCommandBuilder"/>.
/// </summary>
public abstract class ClangToolchainBase : ToolchainBase
{
    private readonly ClangToolchainSettings _settings;

    protected ClangToolchainBase(ClangToolchainSettings settings)
    {
        _settings = settings;
    }

    public override TargetPlatform Platform => _settings.Platform;
    public override TargetArchitecture Architecture => _settings.Architecture;
    public override string Name => _settings.Name;
    public override string Version => _settings.Version;
    public override string CompilerPath => _settings.CompilerPath;
    public override string LinkerPath => _settings.LinkerPath;
    public override string ArchiverPath => _settings.ArchiverPath;
    public override string? SysrootPath => _settings.SysrootPath;
    public override string ObjectFileExtension => _settings.ObjectFileExtension;
    public override string StaticLibraryExtension => _settings.StaticLibraryExtension;
    public override string SharedLibraryExtension => _settings.SharedLibraryExtension;
    public override string ExecutableExtension => _settings.ExecutableExtension;
    public override IReadOnlyDictionary<string, string> Environment => _settings.Environment;
    public override IToolCommandBuilder CommandBuilder => _settings.CommandBuilder;
}
