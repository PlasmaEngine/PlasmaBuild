# WebAssembly builds

`--platform WebAssembly` compiles modules to WebAssembly (`Wasm32`) with [Emscripten](https://emscripten.org) and
links each program into a `.js` loader, a `.wasm` module and an HTML page. The platform is experimental.

The defaults aim at games: threads, SIMD, WebGPU, mimalloc and native WebAssembly exceptions. The `WebAssemblyHello`
example under `examples/` has a console program and a WebGPU triangle.

## Installing Emscripten

PlasmaBuild uses an existing [emsdk](https://emscripten.org/docs/getting_started/downloads.html) install and does
not run `emsdk_env`. Emscripten 4.0.10 or newer is needed; older releases build with warning PB1015, and WebGPU is
not available with them. It looks for Emscripten in this order:

1. `PLASMABUILD_SDK_ROOT/Host<Os>/Emscripten/<version>` (AutoSDK tree)
2. `EMSDK` (the emsdk folder)
3. `EMSCRIPTEN` (the `upstream/emscripten` folder)
4. `emcc` on `PATH`
5. `~/emsdk`, `C:\emsdk`, `/opt/emsdk` and Homebrew's `emscripten`

The version comes from `emscripten-version.txt`, or from `emcc --version` when an install leaves that file out.
`plasmabuild info` and `plasmabuild platforms list` show what was found. Build tools run with the environment
`emsdk_env` would set (`EMSDK`, `EM_CONFIG`, `EMSDK_NODE`, `EMSDK_PYTHON`).

```powershell
git clone https://github.com/emscripten-core/emsdk.git C:\emsdk
C:\emsdk\emsdk install latest
C:\emsdk\emsdk activate latest
$env:EMSDK = "C:\emsdk"
plasmabuild build MyGame --platform WebAssembly -c Development
```

Run the build command from an existing project. If its target restricts platforms, add `SupportedPlatforms.Add(TargetPlatform.WebAssembly);` to its constructor first.

The first build of each combination of settings fills Emscripten's system library cache, which takes a few minutes.

## Building

Sources compile with Emscripten's clang directly, using the flags `em++ --cflags` reports for the target's settings;
programs link with `em++`. Set `PLASMABUILD_EMSCRIPTEN_COMPILER=emcc` to compile through `em++` instead; PlasmaBuild
also does this by itself when `em++ --cflags` does not work with the installed Emscripten.

Static libraries and executables are supported. Everything links into one program, so shared library targets and
`LinkType.Modular` are rejected with PB1014. Thread sanitizer, profile-guided optimization and coverage are
rejected with PB1011; the address and undefined behaviour sanitizers work.

| Configuration | Link |
|---|---|
| Debug | `-O0`, DWARF in the `.wasm`, `ASSERTIONS=2`, stack overflow checks |
| Development | `-O2`, `ASSERTIONS=1`, function names for the profiler and a source map (`.wasm.map`) |
| Release | `-O2`, no assertions |
| Shipping | `-O3`, link-time optimization, no assertions, Closure-minified loader that runs only in browsers (`-sENVIRONMENT=web,worker`) |

## Settings

Targets set `WebAssemblySettings`; the defaults are:

| Setting | Default | Notes |
|---|---|---|
| `Threads` | on | Enable pthread support with `-pthread`. |
| `ThreadPoolSize` | `navigator.hardwareConcurrency` | Override the worker pool size. |
| `AudioWorklet` | off | Enable Emscripten Audio Worklet support. Requires `Threads`. |
| `MainOnWorker` | on | `main()` runs on a worker (`PROXY_TO_PTHREAD`) and renders to an `OffscreenCanvas` |
| `Simd` | on | `-msimd128` |
| `WebGpu` | on | Dawn's WebGPU bindings (`--use-port=emdawnwebgpu`), `#include <webgpu/webgpu.h>` |
| `WebGL` | `None` | `WebGL2` for WebGL 2 |
| `Allocator` | `Mimalloc` | scales with threads; `DlMalloc` or `EmMalloc` are smaller |
| `Exceptions` | `Wasm` | native WebAssembly exceptions; `JavaScript` or `Disabled` |
| `InitialMemory` | 64 MB | mimalloc needs at least this much |
| `AllowMemoryGrowth` | on | Let memory grow at runtime. With threads this adds overhead to JavaScript memory access. |
| `MaximumMemory` | 4 GB | Set the growth limit in bytes. |
| `StackSize` | toolchain default | Set the stack size in bytes. |
| `HtmlShell` | on | Generate a page with a canvas, status line and output panel. |
| `ShellFile` | PlasmaBuild’s page | Choose a custom HTML shell. |
| `PreloadFiles` | none | Package files or folders in a separate `.data` file. |
| `EmbedFiles` | none | Include files or folders directly in the `.wasm`. |
| `Modularize` | off | Emit an ES module with a factory for embedding. Turn off `HtmlShell`. |
| `ExportName` | unset | Choose the name of the exported factory. |
| `ExportedFunctions` | none | Expose compiled functions to JavaScript. |
| `ExportedRuntimeMethods` | none | Expose Emscripten runtime methods to JavaScript. |
| `ShippingLinkTimeOptimization` | on | LTO in Shipping; longer links, faster and smaller code |
| `Async` | `None` | `Jspi` or `Asyncify`, for programs on the browser's main thread only |
| `ExtraLinkerFlags` | none | passed last to `em++` |

Use `WebAssemblyFile` entries to package files. Changing a packed file, shell or JavaScript input triggers a relink.

### WebAssemblyFile

| Property | Meaning |
|---|---|
| `Source` | File or folder to package. |
| `MountPath` | Optional path in the virtual filesystem. Defaults to `/<name>`. |

### ModuleWebAssemblySettings

| Property | Meaning |
|---|---|
| `JsLibraries` | Add JavaScript libraries to every program that links this module. |
| `PreJs` | Insert JavaScript before the generated code. |
| `PostJs` | Insert JavaScript after the generated code. |
| `ExportedFunctions` | Contribute functions to the final program’s export list. |
| `IsEmpty` | Check whether the module contributes any WebAssembly settings. |

### The frame loop

Even on a worker, a browser program must return to the browser between frames: a loop that never returns never
presents a frame, and WebGPU callbacks (adapter, device, buffer mapping) never run. Run frames with
`emscripten_set_main_loop` (or `requestAnimationFrame`) instead of `while (running)`. Waiting on other threads and
blocking file reads are fine on the worker.

## Running

`plasmabuild run MyGame -p WebAssembly [--device browser|serve|node] [-- args]`

- `browser` (default) serves the output folder on `localhost` and opens the page. Arguments after `--` are passed in
  the query (`?arg=...`) and reach `main()`.
- `serve` only serves; it prints the address. `PLASMABUILD_WASM_PORT` picks the port.
- `node` runs the `.js` with emsdk's Node.js and returns the program's exit code; use it for tests in CI. Shipping
  builds run only in browsers, so `node` needs a Debug, Development or Release build (PB3016).

The server sends the headers threads need (`Cross-Origin-Opener-Policy: same-origin`,
`Cross-Origin-Embedder-Policy: require-corp`), serves `.wasm` as `application/wasm` and does not cache.

## Deploying

`plasmabuild deploy MyGame -p WebAssembly -c Shipping --output site` copies the program's files to `site`, writes a
Brotli copy (`.br`) of each large file, and adds example server configuration: `_headers` for static hosts that read
one, and `nginx.conf.example`. Wherever the build is hosted, it must send the two cross-origin isolation headers or
threads are unavailable and the program does not start.

## Tests

The integration tests in `tests/PlasmaBuild.CLI.Tests/WebAssemblyIntegrationTests.cs` build the example in every
configuration, run it with Node.js, compare a build compiled through `em++`, and deploy the Shipping triangle. They
run when `PLASMABUILD_TEST_EMSDK` names an emsdk folder, as the `webassembly` CI job does.

## Not yet supported

WASI, `wasm64` (memory64), Emscripten side modules and streamed asset loading are planned.
