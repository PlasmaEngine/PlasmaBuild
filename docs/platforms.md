# Platforms

Which platforms PlasmaBuild builds for, how far along each one is, and what you need installed.

## Status

- **Supported** features are in use and tested.
- **Experimental** features need validation on your setup.
- **Not implemented** means the feature is planned or in progress.

| Platform | Status | Notes |
| --- | --- | --- |
| Windows | Supported | MSVC or clang-cl, X64, X86 and ARM64. |
| Linux | Supported | Clang or GCC. Tested in CI. |
| FreeBSD | Supported | Clang or GCC. |
| macOS | Supported on Apple Silicon | Apple Clang and full Xcode. Intel builds can also be targeted. |
| iOS | Experimental | Apple Clang, on a Mac. |
| Android | Experimental | NDK builds, packaging and deployment. |
| WebAssembly | Experimental | Emscripten, for browsers. Tested in CI. |
| Other platforms | Via plugins | Added through [platform plugins](plugins.md), including console platforms. |

| Capability | Status |
| --- | --- |
| C# rules, incremental and parallel local builds | Supported |
| Visual Studio, CMake, Rider, VS Code and compilation-database generation | Supported |
| Precompiled headers | Supported |
| Unity builds | Supported |
| Build cache, local and shared | Supported |
| Xcode project generation | Supported for macOS builds |
| Coordinator and dashboard | Experimental |
| Remote build agents | Not implemented |

Run `plasmabuild platforms list` to see the platforms your install knows about and whether each SDK was found.

## What each platform needs

| To build for | Install |
| --- | --- |
| Building PlasmaBuild or plugins from source | The .NET 10 SDK. The Windows, Linux and macOS release binaries are self-contained. |
| Windows | Visual Studio 2022 with the C++ workload. |
| Linux and FreeBSD | Clang 15 or later, or GCC, plus development headers and an archiver. |
| Android | Android NDK r25 or later. Packaging also needs build-tools 35 or newer and a JDK. |
| macOS and iOS | Xcode 15 or later, on a Mac. |
| WebAssembly | Emscripten 4.0.10 or later, from an emsdk install. |

See [SDK selection and architectures](sdks.md) for the values to pass to `--arch` and how to select a compiler. [Platform settings](platform-settings.md) lists the target and module properties.

## Windows

- **ARM64.** Pass `--arch ARM64`. On an ARM64 machine PlasmaBuild uses the native ARM64 MSVC tools.
- **Clang.** Set `PLASMABUILD_WINDOWS_COMPILER=clang-cl` to compile with clang-cl and link with lld-link, using the MSVC headers and libraries.
- **Resources.** `.rc` files in a module are compiled and linked into the executable or DLL.
- **Subsystem and C runtime.** Set these on a target through `WindowsSettings`.

## Linux and FreeBSD

PlasmaBuild uses Clang by default and honours the `CXX`, `CC` and `AR` environment variables, so you can point it at another compiler, including GCC. Shared libraries record their file name as their `SONAME`.

## macOS

PlasmaBuild finds the SDK through `xcrun` and compiles C, C++, Objective-C (`.m`) and Objective-C++ (`.mm`). Through `MacSettings`, a target can be an `.app` bundle or a universal binary for arm64 and x86_64. Links with debug information run `dsymutil`. Add `SupportedPlatforms.Add(TargetPlatform.Mac);` to existing targets. Run `plasmabuild build MyGame -p Mac -a X64` for Intel. Set `MacSettings.UniversalBinary = true;` to include both slices. For a bundle set `MacSettings.AppBundle = true;` and supply your own `MacSettings.BundleIdentifier`. Signing the resulting application is a separate distribution step.

## Android Experimental

Include Android in the supported platforms and provide the activity entry point. An Android target is a shared library, built with the NDK. A target that opts in is also packaged, and can be installed and run from the command line.

```csharp
ConfigureForPlatform(TargetPlatform.Android, () =>
{
    Type = TargetType.SharedLibrary;
    Packaging.ApplicationId = "com.studio.game";
    Packaging.DisplayName = "My Game";
    Packaging.DataDirectories.Add("Data");
    var android = Packaging.Get<PlasmaBuild.Platforms.Android.AndroidPackageSettings>();
    android.Orientation = "landscape";
});
```

### What gets built

- Shipping builds produce an App Bundle (`.aab`). Other configurations produce an APK. Override this with `AndroidPackageSettings.Format` or `PLASMABUILD_ANDROID_PACKAGE_FORMAT`.
- The package is written next to the library. Native libraries are aligned for 16 KB memory pages.
- The manifest comes from your `ManifestTemplate`, or a default `NativeActivity` manifest.
- `AndroidMinSdkVersion` on the target sets the minimum API level.

To build or deploy App Bundles, set `PLASMABUILD_ANDROID_BUNDLETOOL` to your bundletool jar. See [Device builds](devices.md) for SDK paths and device selection.

### Signing

Debug and Development builds are signed with the shared debug key, which is created if it is missing. App Bundles and Shipping builds need your release key. Keep it out of the repository and name it with environment variables:

| Variable | Value |
| --- | --- |
| `PLASMABUILD_ANDROID_KEYSTORE` | The path of the keystore. |
| `PLASMABUILD_ANDROID_KEY_ALIAS` | The alias of the key. |
| `PLASMABUILD_ANDROID_KEYSTORE_PASS` | The keystore password. |
| `PLASMABUILD_ANDROID_KEY_PASS` | The key password, when it differs. |

A password can be written as `env:VARIABLE`, `file:path` or `pass:text`. Passwords reach the signing tools through their environment only and are removed from build output.

### Install and run

```sh
plasmabuild build MyGame -p Android -a ARM64
plasmabuild deploy MyGame -p Android
plasmabuild run MyGame -p Android
```

`deploy` installs the package with `adb`. `run` also starts the app, shows its log until it exits, and stops it when you press Ctrl+C.

## WebAssembly Experimental

`--platform WebAssembly` compiles modules to WebAssembly (`Wasm32`) with [Emscripten](https://emscripten.org) and links each program into a `.js` loader, a `.wasm` module and an HTML page. The defaults suit games: threads with `main()` on a worker, SIMD, WebGPU, mimalloc and native WebAssembly exceptions. A target changes them through `WebAssemblySettings`.

PlasmaBuild uses an existing emsdk install and does not run `emsdk_env`. It checks the `PLASMABUILD_SDK_ROOT` AutoSDK tree first, then `EMSDK`, `EMSCRIPTEN`, `emcc` on `PATH` and the usual install folders. Emscripten 4.0.10 or newer is needed; older releases build with warning `PB1015` and without WebGPU.

If your target restricts platforms, add `SupportedPlatforms.Add(TargetPlatform.WebAssembly);` to its constructor. Stop the server with Ctrl+C before building for Shipping.

```sh
plasmabuild build MyGame -p WebAssembly -c Development
plasmabuild run MyGame -p WebAssembly
plasmabuild build MyGame -p WebAssembly -c Shipping
plasmabuild deploy MyGame -p WebAssembly -c Shipping --output site
```

- `run` serves the build on `localhost` with the cross-origin isolation headers threads need, and opens it in the browser. `--device serve` only serves; `--device node` runs a browser-independent, non-Shipping program with Node.js for CI.
- `deploy --output` copies the program with Brotli copies of large files and example server configuration. The host must send `Cross-Origin-Opener-Policy` and `Cross-Origin-Embedder-Policy`, or the program does not start.
- Static libraries and executables are supported. Everything links into one program, so shared library targets and modular links stop with `PB1014`.
- Run frames with `emscripten_set_main_loop`, not a loop that never returns: the browser presents a frame only when the program returns to it.

## Sanitizers, LTO, PGO and coverage

```sh
plasmabuild build MyGame --sanitize address,undefined
plasmabuild build MyGame -c Shipping --lto
plasmabuild build MyGame --pgo generate
# Run the instrumented binary with a representative workload.
# For Clang, merge the raw profile with llvm-profdata first.
plasmabuild build MyGame --pgo use=default.profdata
plasmabuild build MyGame --coverage
```

The same settings can be set on a target in its rules. Not every toolchain supports every combination; when one cannot build what you asked for, the build stops with `PB1011` and says which part is unsupported.

For browser builds, follow the [WebAssembly setup guide](webassembly.md).
