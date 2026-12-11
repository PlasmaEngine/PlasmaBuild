// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Configuration;

/// <summary>
/// WebAssembly settings of one target as the command builders see them (see
/// <see cref="WebAssemblyTargetSettings"/> for what each means). Paths are absolute.
/// </summary>
public sealed record WebAssemblyCodeGeneration
{
    /// <summary>
    /// The settings of a target that sets none.
    /// </summary>
    public static WebAssemblyCodeGeneration Default { get; } = new WebAssemblyTargetSettings().ToCodeGeneration(Path.GetTempPath());

    public bool Threads { get; init; } = true;
    public int? ThreadPoolSize { get; init; }
    public bool MainOnWorker { get; init; } = true;
    public bool Simd { get; init; } = true;
    public bool WebGpu { get; init; } = true;
    public WebGLVersion WebGL { get; init; }
    public WebAssemblyAllocator Allocator { get; init; }
    public bool AudioWorklet { get; init; }
    public WebAssemblyExceptions Exceptions { get; init; }
    public long InitialMemory { get; init; } = WebAssemblyTargetSettings.DefaultInitialMemory;
    public bool AllowMemoryGrowth { get; init; } = true;
    public long MaximumMemory { get; init; } = WebAssemblyTargetSettings.Wasm32MemoryLimit;
    public long? StackSize { get; init; }
    public WebAssemblyAsync Async { get; init; }
    public bool HtmlShell { get; init; } = true;
    public string? ShellFile { get; init; }
    public IReadOnlyList<WebAssemblyFile> PreloadFiles { get; init; } = [];
    public IReadOnlyList<WebAssemblyFile> EmbedFiles { get; init; } = [];
    public bool Modularize { get; init; }
    public string? ExportName { get; init; }
    public IReadOnlyList<string> ExportedFunctions { get; init; } = [];
    public IReadOnlyList<string> ExportedRuntimeMethods { get; init; } = [];
    public IReadOnlyList<string> ExtraLinkerFlags { get; init; } = [];

    /// <summary>
    /// Problems with the combination of settings, one message each.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (MainOnWorker && !Threads)
            errors.Add("WebAssembly MainOnWorker needs Threads; turn Threads on or MainOnWorker off.");
        if (AudioWorklet && !Threads)
            errors.Add("WebAssembly AudioWorklet needs Threads.");
        if (ThreadPoolSize is < 0)
            errors.Add("WebAssembly ThreadPoolSize cannot be negative.");
        if (InitialMemory <= 0 || InitialMemory % 65536 != 0)
            errors.Add("WebAssembly InitialMemory must be a positive multiple of 64 KB.");
        if (AllowMemoryGrowth && (MaximumMemory < InitialMemory || MaximumMemory > WebAssemblyTargetSettings.Wasm32MemoryLimit || MaximumMemory % 65536 != 0))
            errors.Add("WebAssembly MaximumMemory must be a multiple of 64 KB between InitialMemory and 4 GB.");
        if (!AllowMemoryGrowth && InitialMemory > WebAssemblyTargetSettings.Wasm32MemoryLimit)
            errors.Add("WebAssembly InitialMemory cannot exceed 4 GB.");
        if (MainOnWorker && Async != WebAssemblyAsync.None)
            errors.Add("WebAssembly Async is for programs on the browser's main thread; it cannot be combined with MainOnWorker.");
        return errors;
    }
}
