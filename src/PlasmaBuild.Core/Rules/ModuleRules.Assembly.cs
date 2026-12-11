// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

public abstract partial class ModuleRules
{
    /// <summary>
    /// Assembly sources to build, relative to <see cref="SourceDirectory"/>: <c>.asm</c> with MASM (x86, x64) or
    /// armasm64 (ARM64) on Windows, and <c>.S</c> (run through the C preprocessor) or <c>.s</c> with the Clang or
    /// GCC driver elsewhere. Sources the toolchain's assembler does not take are skipped, so one list can name the
    /// sources of several platforms; sources in <c>Platforms/&lt;Name&gt;/</c> folders build only for that platform.
    /// </summary>
    public List<string> AssemblySources { get; } = [];

    /// <summary>
    /// Whether every assembly source in <see cref="SourceDirectory"/> that the toolchain's assembler takes is built,
    /// in addition to <see cref="AssemblySources"/>. Off by default, because vendored code often keeps assembly for
    /// several architectures side by side.
    /// </summary>
    public bool CollectAssemblySources { get; set; }

    /// <summary>
    /// Flags passed to the assembler after the generated ones. MASM and armasm get neither the module's C/C++
    /// definitions nor its compiler flags, so assembler symbols go here (<c>/D</c> for MASM, <c>-predefine</c> for
    /// armasm).
    /// </summary>
    public List<string> AdditionalAssemblerFlags { get; } = [];

    /// <summary>
    /// Whether the rule asks for assembly sources to be built.
    /// </summary>
    public bool HasAssemblySources => AssemblySources.Count > 0 || CollectAssemblySources;
}
