# Workbench, platforms and build services

## Windows Workbench

Open **PlasmaBuild** from Start or run `PlasmaBuildUI.exe .` in the project folder. The Windows download includes the PlasmaUI application. Building the UI from source separately requires access to the private PlasmaUI submodule. CLI users can build the CLI project alone.

1. Use Ctrl+O to open a project or create one from the start screen. In Settings (Ctrl+,), check **PlasmaBuild CLI**. Choose **Browse** or **Find it for me** if the executable is missing. Set the number of simultaneous actions and, optionally, an editor command using `{file}` and `{line}`.
2. On **Project** (Ctrl+2), inspect the dependency graph and select a workspace, target or module. Ctrl+K searches names and commands. Create rules with the new module, target or workspace sheets. F5 reloads rules.
3. Choose target, platform, architecture and configuration. F7 builds, Ctrl+Shift+B rebuilds and Shift+F5 cancels. In **Build** (Ctrl+1), use Actions to inspect timings, Problems to open a diagnostic, Output for the tool log and History for previous runs.
4. In **Project files**, select generators and generate their files. Ctrl+Shift+O opens the IDE chooser. For Visual Studio select the generated launcher and its configuration. F5 in Visual Studio debugs, Ctrl+F5 launches without debugging. **Tools > Options > PlasmaBuild > Build before run** controls the extension's build and output check. The VSIX needs Visual Studio 2022 or newer even when generating a 2019 solution.
5. On **Coordinator** (Ctrl+3) start a local coordinator or connect to `127.0.0.1:5051`. Refresh the status and check the active agent before enabling distributed work. Use **Stop coordinator** for a process started here.

## Workbench command line

Use `PlasmaBuildUI.exe --help` for the installed options. To capture the Project screen headlessly from a project root, run `PlasmaBuildUI.exe --screenshot project.png --size 1280x800 --screen project .`.

| Option | Values or effect |
|---|---|
| `--settings DIR`, `--theme NAME` | Override the default `%APPDATA%\PlasmaBuildUI\Settings.json` location with a folder and select dark, light or system. |
| `--screen NAME`, `--select NAME` | Open start, build, project, coordinator or settings. Select a workspace, target or module on Project. |
| `--show NAME` | Open ide, generate, generating, newmodule, newtarget, newworkspace, newproject, palette, problems, actions, output or history. |
| `--run OPERATION` | Actually build, rebuild, clean or generate the selected project files, including in screenshot mode. |
| `--replay FILE`, `--pace MS` | Replay a saved build log with a delay between lines (default 4 ms). |
| `--coordinator-status FILE` | Read captured `coordinator status --json` output. |
| `--screenshot FILE`, `--size WIDTHxHEIGHT`, `--after MS` | Save a PNG and quit. Default size is 1440x900. Delay capture after reading rules. |

## Platform and SDK selection

Run `plasmabuild info` and `plasmabuild platforms list` first. The following are SDK architecture lists. A successful build also requires matching host tools, libraries and target rules. The release archive's architecture identifies the host running the CLI. Specify the build architecture with `--arch`.

| Platform | Architectures | Setup |
|---|---|---|
| Windows | X64, X86, ARM64 | Visual Studio C++ tools and Windows SDK. Set `PLASMABUILD_WINDOWS_COMPILER` to `msvc`, `clang-cl` or a path to `clang-cl.exe`. Install LLVM with lld-link for Clang. |
| Linux | X64, ARM64, ARMv7 | On Linux install Clang or GCC and development headers. `CXX` selects the driver, then the C++ counterpart of `CC`, then automatic detection preferring Clang. `AR` selects the archiver. |
| FreeBSD | X64, ARM64 | Use FreeBSD's Clang or select GCC with the same variables. |
| Mac | ARM64, X64 | Use Xcode or Command Line Tools on macOS. `MACOSX_DEPLOYMENT_TARGET` sets the minimum OS. |
| iOS | ARM64, X64 (simulator) | Use Xcode on a Mac. Check the active SDK with `xcrun`. |
| Android | ARM64, ARMv7, X64, X86 | Set `ANDROID_NDK_HOME` or `ANDROID_NDK_ROOT`, or install the NDK under `ANDROID_HOME` or `ANDROID_SDK_ROOT`. For packaging install SDK build-tools, a JDK (`JAVA_HOME`) and adb. |
| WebAssembly | Wasm32 | Install and activate emsdk with Emscripten 4.0.10 or newer. Set `EMSDK` to its root, `EMSCRIPTEN` to the emcc directory or put emcc on `PATH`. |

`PLASMABUILD_SDK_ROOT` is the AutoSDK root (for example `HostWin64/Emscripten/<version>` beneath it). `PLASMA_SDK_ROOT` is a separate value passed to project rules by `--sdk-root`. `PLASMABUILD_PLATFORM_PATH` adds plugin search folders separated by `;` on Windows or `:` on Unix. Generated Visual Studio projects prefer `PLASMABUILD_EXECUTABLE`, then `PLASMA_BUILD_DIR`, the workspace's `Data/Tools/PlasmaBuild` and finally `PATH`.

The CLI registry also accepts X86 on Linux and FreeBSD and ARMv7 on FreeBSD. These combinations are absent from the corresponding SDK architecture lists. GCC builds for the host. For another architecture use Clang with matching headers and libraries. Verify your toolchain before relying on these combinations.

## Device builds

For Android, use a SharedLibrary target with Android in `SupportedPlatforms` and opt into packaging. Choose `Packaging.ApplicationId` and `Packaging.Enabled = true`. Use a native entry point suitable for the chosen activity. APK is the normal development format. Shipping defaults to an App Bundle. Set `PLASMABUILD_ANDROID_PACKAGE_FORMAT` to override it and `PLASMABUILD_ANDROID_BUNDLETOOL` to the bundletool jar. For release signing set `PLASMABUILD_ANDROID_KEYSTORE`, `PLASMABUILD_ANDROID_KEY_ALIAS`, `PLASMABUILD_ANDROID_KEYSTORE_PASS` and, if different, `PLASMABUILD_ANDROID_KEY_PASS` outside source control. Check `adb devices` and replace SERIAL with a connected device.

```shell
plasmabuild build Mobile -p Android -a ARM64
plasmabuild deploy Mobile -p Android -a ARM64 --device SERIAL
plasmabuild run Mobile -p Android -a ARM64 --device SERIAL
```

For WebAssembly add `SupportedPlatforms.Add(TargetPlatform.WebAssembly)` if the target restricts platforms. Set `PLASMABUILD_EMSCRIPTEN_COMPILER=emcc` to use the driver for compilation. `EMSDK_NODE` and `EMSDK_PYTHON` identify emsdk tools. Set `PLASMABUILD_WASM_PORT` for a fixed server port. Browser builds with threads need cross-origin isolation. Use the supplied server or the configuration examples written by deploy. Node runs need a non-Shipping program that can run without browser APIs.

```shell
plasmabuild build Hello -p WebAssembly
plasmabuild run Hello -p WebAssembly --device serve
```

Stop the server with Ctrl+C before switching builds. Use `--device browser` to open the page automatically. For publication, build Shipping before deploying that configuration.

```shell
plasmabuild build Hello -p WebAssembly -c Shipping
plasmabuild deploy Hello -p WebAssembly -c Shipping --output site
```

## Local and shared cache

The CLI uses a parallel local executor by default. Independent targets share the job limit. A second unchanged build should skip compilation and linking. After cleaning, restored outputs count as cache hits. Compare `plasmabuild explain Hello --all` and `plasmabuild build Hello --dry-run` before forcing a rebuild.

`plasmabuild cache stats` shows the local directory. Defaults are `%LOCALAPPDATA%\PlasmaBuild\Cache`, `~/Library/Caches/PlasmaBuild` on macOS and `$XDG_CACHE_HOME/plasmabuild` (normally `~/.cache/plasmabuild`) elsewhere. Override with `PLASMABUILD_CACHE_DIR` and `PLASMABUILD_CACHE_MAX_SIZE` (default 10 GiB, accepts `512M`, `20G` or bytes).

Start `plasmabuild cache serve --port 8080 --max-size 20G` in one terminal. In another run `plasmabuild rebuild Hello --remote-cache http://127.0.0.1:8080`. Stop with Ctrl+C. A shared cache exchanges outputs between builds. It does not execute jobs. Set `PLASMABUILD_CACHE_TOKEN` on both ends. Without a token, anyone who can reach the server can read and write build outputs. Keep the default loopback binding for local testing. Use trusted storage and protected transport for a team cache.

## Coordinator and dashboard

The experimental coordinator listens on loopback. Start `plasmabuild coordinator start --dashboard` in a terminal and leave it running. From the project directory in another terminal run the following.

```shell
plasmabuild coordinator status --address 127.0.0.1:5051 --json
plasmabuild build Hello --distribute --coordinator 127.0.0.1:5051
```

Check for an active embedded agent. The hybrid executor routes process actions through that agent on this computer. An up-to-date target may send no work. To try a separate port use `--port` on start, `--address` on status and `--coordinator` on build. Use `--cas-path` for the blob and action-result directories (default `PlasmaBuild/coordinator-cas` under system temp). Stop with Ctrl+C in the first terminal. Remote agents are unavailable. Leave `--redis` unset because the startup display echoes it and persistence uses local files.

Open http://127.0.0.1:5172/ or choose `--dashboard-port` at startup. Check Agents, Jobs, History and Cache for coordinator activity. The embedded host exposes `/api/health`, `/api/stats` and `/api/agents`. Health alone does not confirm an active agent. The Settings page's Save button does not persist changes. Use startup flags or configure the standalone dashboard's `PlasmaBuildNet` section in `appsettings.json` before launch.
