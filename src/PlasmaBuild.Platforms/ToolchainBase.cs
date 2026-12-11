// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Platforms;

/// <summary>
/// Base class for all toolchain implementations.
/// </summary>
public abstract class ToolchainBase : IToolchain
{
    public abstract TargetPlatform Platform { get; }
    public abstract TargetArchitecture Architecture { get; }
    public abstract string Name { get; }
    public abstract string Version { get; }
    public abstract string CompilerPath { get; }
    public abstract string LinkerPath { get; }
    public abstract string ArchiverPath { get; }
    public virtual string? SysrootPath => null;

    public abstract string ObjectFileExtension { get; }
    public abstract string StaticLibraryExtension { get; }
    public abstract string SharedLibraryExtension { get; }
    public abstract string ExecutableExtension { get; }

    public virtual IReadOnlyDictionary<string, string> Environment => new Dictionary<string, string>();

    public abstract IToolCommandBuilder CommandBuilder { get; }

    /// <summary>
    /// Toolchains whose arguments come from a <see cref="Core.Toolchains.ClangCommandBuilder"/> assemble <c>.S</c>
    /// and <c>.s</c> files with their compiler driver.
    /// </summary>
    public virtual IAssembler? Assembler => CommandBuilder is Core.Toolchains.ClangCommandBuilder clang
        ? new Core.Toolchains.ClangAssembler(CompilerPath, clang)
        : null;

    public virtual string? ResourceCompilerPath => null;

    public virtual string GetImportLibraryFileName(string outputName, TargetType targetType) =>
        outputName + StaticLibraryExtension;
}
