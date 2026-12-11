// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Windows settings of a target, used by the MSVC and clang-cl toolchains and ignored elsewhere.
/// </summary>
public sealed class WindowsTargetSettings
{
    /// <summary>
    /// The subsystem an executable runs in. By default the linker picks it from the entry point: <c>main</c> runs in
    /// a console, <c>WinMain</c> in a window.
    /// </summary>
    public WindowsSubsystem Subsystem { get; set; }

    /// <summary>
    /// Whether to link the C and C++ runtime statically (<c>/MT</c>, <c>/MTd</c> in Debug) instead of using the
    /// runtime DLLs (<c>/MD</c>, <c>/MDd</c>). Every module and library linked into one binary must agree.
    /// </summary>
    public bool StaticRuntimeLibrary { get; set; }
}
