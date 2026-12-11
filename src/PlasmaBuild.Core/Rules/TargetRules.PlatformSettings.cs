// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

public abstract partial class TargetRules
{
    /// <summary>
    /// Settings used when this target is built for macOS: universal binaries and application bundles.
    /// </summary>
    public MacTargetSettings MacSettings { get; } = new();

    /// <summary>
    /// Settings used when this target is built with MSVC or clang-cl: subsystem and C runtime library.
    /// </summary>
    public WindowsTargetSettings WindowsSettings { get; } = new();

    /// <summary>
    /// Settings used when this target is built for WebAssembly: threads, SIMD, WebGPU, memory, the HTML page and
    /// files in the virtual file system.
    /// </summary>
    public WebAssemblyTargetSettings WebAssemblySettings { get; } = new();
}
