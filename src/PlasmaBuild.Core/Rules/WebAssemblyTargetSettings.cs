// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// WebAssembly settings of a target, used when it is built for <see cref="TargetPlatform.WebAssembly"/> and ignored
/// on other platforms. The defaults suit games: the program runs on a worker thread with real threads, SIMD and
/// WebGPU, so a normal <c>while (running) Tick();</c> loop and a job system work unchanged.
/// </summary>
public sealed class WebAssemblyTargetSettings
{
    /// <summary>
    /// Smallest memory size, in bytes, the allocators work with; mimalloc reserves more up front than the default
    /// allocator and fails with less.
    /// </summary>
    public const long DefaultInitialMemory = 64L * 1024 * 1024;

    /// <summary>
    /// Largest memory a 32-bit WebAssembly program can address: 4 GB.
    /// </summary>
    public const long Wasm32MemoryLimit = 4L * 1024 * 1024 * 1024;

    /// <summary>
    /// Whether code is compiled and linked with threads (<c>-pthread</c>): C++ threads run on Web Workers that share
    /// the program's memory. The page must be served with the <c>Cross-Origin-Opener-Policy: same-origin</c> and
    /// <c>Cross-Origin-Embedder-Policy: require-corp</c> headers, which <c>plasmabuild run</c> does.
    /// </summary>
    public bool Threads { get; set; } = true;

    /// <summary>
    /// Number of workers started with the program, so threads start without waiting for the browser. Null starts
    /// one per logical processor (<c>navigator.hardwareConcurrency</c>).
    /// </summary>
    public int? ThreadPoolSize { get; set; }

    /// <summary>
    /// Whether <c>main()</c> runs on a worker thread instead of the browser's main thread
    /// (<c>-sPROXY_TO_PTHREAD</c>), so file and thread waits do not freeze the page. Needs <see cref="Threads"/>. The
    /// canvas is handed to the worker as an <c>OffscreenCanvas</c> for rendering. Frames still need
    /// <c>emscripten_set_main_loop</c> (or <c>requestAnimationFrame</c>): a loop that never returns to the browser
    /// never presents a frame or receives WebGPU callbacks.
    /// </summary>
    public bool MainOnWorker { get; set; } = true;

    /// <summary>
    /// Whether Shipping builds use link-time optimization, which inlines across modules and lets the linker remove
    /// more unused code. On by default; Shipping links then take longer.
    /// </summary>
    public bool ShippingLinkTimeOptimization { get; set; } = true;

    /// <summary>
    /// Whether to compile with 128-bit SIMD (<c>-msimd128</c>). Every current browser supports it.
    /// </summary>
    public bool Simd { get; set; } = true;

    /// <summary>
    /// Whether an executable links the WebGPU bindings (Dawn's <c>emdawnwebgpu</c> port, <c>webgpu/webgpu.h</c>).
    /// </summary>
    public bool WebGpu { get; set; } = true;

    /// <summary>
    /// WebGL version an executable links support for, for renderers that use OpenGL ES.
    /// </summary>
    public WebGLVersion WebGL { get; set; } = WebGLVersion.None;

    /// <summary>
    /// The <c>malloc</c> implementation. mimalloc scales across threads; the default allocator serialises them.
    /// </summary>
    public WebAssemblyAllocator Allocator { get; set; } = WebAssemblyAllocator.Mimalloc;

    /// <summary>
    /// Whether to link Wasm audio worklets (<c>-sAUDIO_WORKLET</c>), so a C++ mixer can run on the audio thread.
    /// Needs <see cref="Threads"/>.
    /// </summary>
    public bool AudioWorklet { get; set; }

    /// <summary>
    /// How C++ exceptions are implemented for modules that enable them. Modules that disable exceptions are compiled
    /// without them in every mode.
    /// </summary>
    public WebAssemblyExceptions Exceptions { get; set; } = WebAssemblyExceptions.Wasm;

    /// <summary>
    /// Memory size at start-up, in bytes.
    /// </summary>
    public long InitialMemory { get; set; } = DefaultInitialMemory;

    /// <summary>
    /// Whether memory grows on demand up to <see cref="MaximumMemory"/>. With threads, JavaScript reads of memory are
    /// a little slower after it grows; set <see cref="InitialMemory"/> high enough and turn this off for the fastest
    /// shipping builds.
    /// </summary>
    public bool AllowMemoryGrowth { get; set; } = true;

    /// <summary>
    /// Largest memory size, in bytes, when <see cref="AllowMemoryGrowth"/> is on. 4 GB is the 32-bit limit.
    /// </summary>
    public long MaximumMemory { get; set; } = Wasm32MemoryLimit;

    /// <summary>
    /// Stack size of the main thread, in bytes, or null for Emscripten's default.
    /// </summary>
    public long? StackSize { get; set; }

    /// <summary>
    /// How C++ code may wait for JavaScript promises. Running <c>main()</c> on a worker (<see cref="MainOnWorker"/>)
    /// is faster than either; these are for code that must stay on the browser's main thread.
    /// </summary>
    public WebAssemblyAsync Async { get; set; } = WebAssemblyAsync.None;

    /// <summary>
    /// Whether an executable also gets an HTML page (<c>&lt;Name&gt;.html</c>) that loads it, with a canvas and a
    /// console panel. Off for programs embedded in a site's own page or run with Node only.
    /// </summary>
    public bool HtmlShell { get; set; } = true;

    /// <summary>
    /// HTML template of the page, relative to the project root, or null for PlasmaBuild's template. It must contain
    /// <c>{{{ SCRIPT }}}</c> where the loader script goes.
    /// </summary>
    public string? ShellFile { get; set; }

    /// <summary>
    /// Files or folders packed into <c>&lt;Name&gt;.data</c> and loaded into the virtual file system before
    /// <c>main()</c> starts. Large game content should be streamed instead.
    /// </summary>
    public List<WebAssemblyFile> PreloadFiles { get; } = [];

    /// <summary>
    /// Files or folders compiled into the <c>.wasm</c> itself. Only for small files.
    /// </summary>
    public List<WebAssemblyFile> EmbedFiles { get; } = [];

    /// <summary>
    /// Whether the JavaScript loader is an ES module exporting a factory (<c>-sMODULARIZE -sEXPORT_ES6</c>), for
    /// embedding the program in another page instead of the generated one.
    /// </summary>
    public bool Modularize { get; set; }

    /// <summary>
    /// Name of the factory a modularized loader exports, or null for Emscripten's default.
    /// </summary>
    public string? ExportName { get; set; }

    /// <summary>
    /// C functions JavaScript can call, without the leading underscore (<c>main</c> is always exported).
    /// </summary>
    public List<string> ExportedFunctions { get; } = [];

    /// <summary>
    /// Emscripten runtime helpers JavaScript can call, such as <c>ccall</c> or <c>FS</c>.
    /// </summary>
    public List<string> ExportedRuntimeMethods { get; } = [];

    /// <summary>
    /// Extra linker flags, such as <c>-sKEY=VALUE</c> settings PlasmaBuild has no property for.
    /// </summary>
    public List<string> ExtraLinkerFlags { get; } = [];

    /// <summary>
    /// The settings as an immutable record for the command builders, with paths resolved against
    /// <paramref name="projectRoot"/>.
    /// </summary>
    public WebAssemblyCodeGeneration ToCodeGeneration(string projectRoot) => new()
    {
        Threads = Threads,
        ThreadPoolSize = ThreadPoolSize,
        MainOnWorker = MainOnWorker,
        Simd = Simd,
        WebGpu = WebGpu,
        WebGL = WebGL,
        Allocator = Allocator,
        AudioWorklet = AudioWorklet,
        Exceptions = Exceptions,
        InitialMemory = InitialMemory,
        AllowMemoryGrowth = AllowMemoryGrowth,
        MaximumMemory = MaximumMemory,
        StackSize = StackSize,
        Async = Async,
        HtmlShell = HtmlShell,
        ShellFile = ShellFile == null ? null : Path.GetFullPath(ShellFile, projectRoot),
        PreloadFiles = PreloadFiles.Select(file => file.Resolve(projectRoot)).ToList(),
        EmbedFiles = EmbedFiles.Select(file => file.Resolve(projectRoot)).ToList(),
        Modularize = Modularize,
        ExportName = ExportName,
        ExportedFunctions = ExportedFunctions.ToList(),
        ExportedRuntimeMethods = ExportedRuntimeMethods.ToList(),
        ExtraLinkerFlags = ExtraLinkerFlags.ToList()
    };
}

/// <summary>
/// WebAssembly link contributions of a module, gathered along public dependencies into the program that links it.
/// </summary>
public sealed class ModuleWebAssemblySettings
{
    /// <summary>
    /// JavaScript libraries (<c>--js-library</c>) implementing functions the module imports, relative to the module's
    /// source directory or absolute.
    /// </summary>
    public List<string> JsLibraries { get; } = [];

    /// <summary>
    /// JavaScript run before the program's own (<c>--pre-js</c>), relative to the module's source directory.
    /// </summary>
    public List<string> PreJs { get; } = [];

    /// <summary>
    /// JavaScript run after the program's own (<c>--post-js</c>), relative to the module's source directory.
    /// </summary>
    public List<string> PostJs { get; } = [];

    /// <summary>
    /// C functions JavaScript can call, without the leading underscore.
    /// </summary>
    public List<string> ExportedFunctions { get; } = [];

    /// <summary>
    /// Whether the module contributes anything.
    /// </summary>
    public bool IsEmpty => JsLibraries.Count == 0 && PreJs.Count == 0 && PostJs.Count == 0 && ExportedFunctions.Count == 0;
}

/// <summary>
/// A file or folder placed in a WebAssembly program's virtual file system.
/// </summary>
/// <param name="Source">The file or folder, relative to the project root or absolute.</param>
/// <param name="MountPath">Where it appears in the virtual file system, such as <c>/Content</c>; null mounts it at
/// <paramref name="Source"/>'s own path.</param>
public sealed record WebAssemblyFile(string Source, string? MountPath = null)
{
    /// <summary>
    /// The same entry with an absolute <see cref="Source"/>.
    /// </summary>
    public WebAssemblyFile Resolve(string projectRoot) => this with { Source = Path.GetFullPath(Source, projectRoot) };
}

/// <summary>
/// WebGL support linked into a WebAssembly executable.
/// </summary>
public enum WebGLVersion
{
    None,

    /// <summary>
    /// WebGL 2 (OpenGL ES 3.0).
    /// </summary>
    WebGL2
}

/// <summary>
/// <c>malloc</c> implementation of a WebAssembly program.
/// </summary>
public enum WebAssemblyAllocator
{
    /// <summary>
    /// mimalloc: fast with many threads.
    /// </summary>
    Mimalloc,

    /// <summary>
    /// dlmalloc, Emscripten's default.
    /// </summary>
    DlMalloc,

    /// <summary>
    /// emmalloc: smallest code, slower.
    /// </summary>
    EmMalloc
}

/// <summary>
/// How C++ exceptions are implemented in WebAssembly.
/// </summary>
public enum WebAssemblyExceptions
{
    /// <summary>
    /// Native WebAssembly exception handling (<c>-fwasm-exceptions</c>): no cost until thrown.
    /// </summary>
    Wasm,

    /// <summary>
    /// Exceptions emulated through JavaScript (<c>-fexceptions</c>): slow; for very old browsers only.
    /// </summary>
    JavaScript,

    /// <summary>
    /// No exceptions: every module compiles with <c>-fno-exceptions</c>.
    /// </summary>
    Disabled
}

/// <summary>
/// How C++ code waits for JavaScript promises in WebAssembly.
/// </summary>
public enum WebAssemblyAsync
{
    None,

    /// <summary>
    /// JavaScript Promise Integration (<c>-sJSPI</c>): cheap, but not yet in every browser.
    /// </summary>
    Jspi,

    /// <summary>
    /// Asyncify (<c>-sASYNCIFY</c>): works everywhere, but makes code larger and slower.
    /// </summary>
    Asyncify
}
