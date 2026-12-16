# Platform and SDK selection

Run `plasmabuild info` and `plasmabuild platforms list` first. The following are SDK architecture lists. A successful build also requires matching host tools, libraries and target rules. The release archive's architecture identifies the host running the CLI. Specify the build architecture with `--arch`.

## Supported architectures

| Platform | Architectures | Setup |
|---|---|---|
| Windows | X64, X86, ARM64 | Visual Studio C++ tools and Windows SDK. Set `PLASMABUILD_WINDOWS_COMPILER` to `msvc`, `clang-cl` or a path to `clang-cl.exe`. Install LLVM with lld-link for Clang. |
| Linux | X64, ARM64, ARMv7 | On Linux install Clang or GCC and development headers. `CXX` selects the driver, then the C++ counterpart of `CC`, then automatic detection preferring Clang. `AR` selects the archiver. |
| FreeBSD | X64, ARM64 | Use FreeBSD's Clang or select GCC with the same variables. |
| Mac | ARM64, X64 | Use full Xcode on macOS. Check `xcrun --sdk macosx --find clang++`. `MACOSX_DEPLOYMENT_TARGET` overrides the default minimum OS of 13.3 for compiled programs. |
| iOS | ARM64, X64 (simulator) | Use Xcode on a Mac. Check the active SDK with `xcrun`. |
| Android | ARM64, ARMv7, X64, X86 | Set `ANDROID_NDK_HOME` or `ANDROID_NDK_ROOT`, or install the NDK under `ANDROID_HOME` or `ANDROID_SDK_ROOT`. For packaging install SDK build-tools, a JDK (`JAVA_HOME`) and adb. |
| WebAssembly | Wasm32 | Install and activate emsdk with Emscripten 4.0.10 or newer. Set `EMSDK` to its root, `EMSCRIPTEN` to the emcc directory or put emcc on `PATH`. |

`PLASMABUILD_SDK_ROOT` is the AutoSDK root (for example `HostWin64/Emscripten/<version>` beneath it). `PLASMA_SDK_ROOT` is a separate value passed to project rules by `--sdk-root`. `PLASMABUILD_PLATFORM_PATH` adds plugin search folders separated by `;` on Windows or `:` on Unix. Generated Visual Studio projects prefer `PLASMABUILD_EXECUTABLE`, then `PLASMA_BUILD_DIR`, the workspace's `Data/Tools/PlasmaBuild` and finally `PATH`.

## Cross builds

The CLI registry also accepts X86 on Linux and FreeBSD and ARMv7 on FreeBSD. These combinations are absent from the corresponding SDK architecture lists. GCC builds for the host. For another architecture use Clang with matching headers and libraries. Verify your toolchain before relying on these combinations.

Check [platform requirements](platforms.md) and [device builds](devices.md) before deploying.
