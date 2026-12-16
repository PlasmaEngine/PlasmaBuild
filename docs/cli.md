# CLI reference

Run `plasmabuild --version` to identify the installed build. Use `plasmabuild --help` or append `--help` (`-h`, `-?`) at any command level. Run project commands from the project root. Name the target explicitly when there are several. Check the selected target with `--dry-run` before building. A misspelled name can fall back to the first target.

| Global option | Effect |
|---|---|
| `-v, --verbose` | Print action commands and exception traces. |
| `-q, --quiet` | Keep errors and the final summary. |
| `--no-color` | Disable colour, as does a nonempty `NO_COLOR`. |
| `--sdk-root PATH` | Set `PLASMA_SDK_ROOT` for rules and child processes for this invocation. |

## Create projects and rules

Use C# identifiers for names. All four `create` commands accept `-p, --path DIR` and `--json`. The path is the parent for a project or the destination within the current project for individual rules. Check warnings in the result before assuming a target was updated.

| Command | Options and behaviour |
|---|---|
| `create project NAME` | `--template console` (default) creates a runnable Windows and Mac project. The `game` template requires a `main` function. `library` creates a static library and `empty` creates only the directory. |
| `create module NAME` | `-t, --type Runtime`, `--language Cpp` or `CSharp`, repeat `--target NAME` to update targets. The source stub is C++ even when the language property is changed. |
| `create target NAME` | `-t, --type Executable`, repeat `--module NAME` to populate `ExtraModules`. Edit `SupportedPlatforms` for other platforms. |
| `create workspace NAME` | Repeat `--target NAME` to populate `TargetNames`. |

The older `generate module NAME [-t TYPE] [-p DIR]` and `generate target NAME [-t TYPE]` write templates directly and can overwrite files. Long forms are `--type` and `--path`. Check `SourceDirectory` after changing the path and add the module to the target yourself. Use a real enum member such as `Runtime` or `Executable`.

## Build, rebuild and clean

`build [TARGET]` and `rebuild [TARGET]` share the options below. Rebuild cleans the selected output scope first. Only `build` accepts `--clean` (clean first) and `--dry-run` (plan only).

| Options | Effect |
|---|---|
| `-p, --platform NAME` | Select the target platform. Defaults to the host platform. |
| `-a, --arch ARCH` | Use the host architecture by default, or the target platform’s default for a cross build. |
| `-c, --configuration CONFIG` | Choose Debug, Development (default), Release or Shipping. |
| `-j, --jobs N` | At least 1. Overrides the target job cap. Use 1 to isolate concurrency problems. |
| `--sequential-targets` | Serialize targets while keeping actions within a target parallel. |
| `-k, --keep-going` | After errors, continue independent work. The build still fails. |
| `--monolithic` | Compile library dependencies into one binary in the `_Monolithic` output tree. |
| `--no-unity` | Compile sources separately for this invocation. |
| `--distribute` | Use the experimental local coordinator and embedded agent. |
| `--coordinator HOST:PORT` | Set the coordinator address. Defaults to `127.0.0.1:5051`. |
| `--no-cache` | Skip cache reads and writes for stale actions. Current actions still skip. |
| `--remote-cache URL` | Connect to a shared HTTP build cache. |
| `--remote-cache-read-only` | Allow restores without uploading new outputs. |
| `--sanitize LIST` | Repeat or comma-separate `address`, `undefined` and `thread`. Check compiler support. |
| `--lto` | Enable link-time optimization. |
| `--coverage` | Instrument code for coverage with a supported Clang or GCC toolchain. |
| `--pgo generate[=PATH]` | Build an instrumented program. Run a representative workload and prepare the profile with your compiler’s tools. |
| `--pgo use=PATH` | Rebuild using the prepared profile. |
| `--diagnostics-format FORMAT` | `console` or `visualstudio`. Build also advertises `clang`. |
| `--emit-events` | Stream JSON Lines events for tools. |
| `--result-json FILE` | Write status, outputs, counts and diagnostics as JSON. |
| `--trace FILE` | Write timing events for a Chrome trace viewer. |

`clean [TARGET]` accepts `-p, --platform` and `-c, --configuration`. Omitted filters match all. A named target narrows cleanup to its intermediates and link outputs. **`clean --all` removes the entire Intermediate and Binaries trees**, as does an unfiltered clean without a target. The per-user cache is separate.

## Inspect and explain

- `info` prints host and detected SDK information. `platforms list [--json]` includes plugin origins and SDK state.
- `inspect [-p PLATFORM] [-a ARCH] [-c CONFIG] [--format json]` evaluates rules and returns workspaces, targets and modules. Inspection defaults to X64. Specify the context explicitly for cross builds.
- `explain [TARGET]` accepts the platform, architecture and configuration options above, `--monolithic`, `--no-unity` and `--result-json FILE`. Use `--all` for current actions too, or `--file PATH` to see actions reading or producing a particular file.
- `unity check [TARGET]` accepts the same three context options. Repeat `-m, --module NAME` to limit the check. It checks potential batches even if unity is disabled. `--all` includes third-party modules.

## Generate project files

Run `generate list [--json]` to check generator availability, filenames and command arguments. Use `generate project -t Hello -i vs2022` for one target or `generate workspace -w Hello -i vs2026` for a workspace. Long options are `--target`, `--workspace` and `--ide`.

Visual Studio supporting files go under `Intermediate/ProjectFiles`.

| IDE | Open |
|---|---|
| `vs2019` | Open the generated `.sln` in Visual Studio 2019. |
| `vs2022` (default outside macOS) | Open the generated `.sln` in Visual Studio 2022. |
| `vs2026` | Open the generated `.slnx` in Visual Studio 2026. |
| `vscode` | The `.code-workspace` file and merged `.vscode` settings. |
| `rider` | `CMakeLists.txt` for indexing. Build and run targets call PlasmaBuild. |
| `cmake` | `CMakeLists.txt` for native CMake builds. Choose one CMake generator per directory. |
| `xcode` (default on macOS) | The generated Xcode project on a Mac with the SDK installed. |

`generate compile-commands` writes `compile_commands.json` at the root. Choose `-t, --target NAME` or `-w, --workspace NAME`. Set `-p, --platform`, `-a, --arch` and `-c, --configuration` for the tooling context and `-o, --output FILE` for a different destination.

## Run and deploy

Build first. Repeat the same `-p, --platform`, `-a, --arch`, `-c, --configuration` and `--monolithic` selection. Both commands take `-d, --device DEVICE` and `--diagnostics-format console` or `visualstudio`.

- `run [TARGET] [-- ARGS...]` launches the existing host executable and returns its exit code. `--working-directory DIR` changes its starting directory.
- `deploy [TARGET] -o DIR` (`--output`) stages a host executable, neighbouring shared libraries, runtime executables and applicable post-build files. Verify data files in the staged directory.
- On Android use an adb serial as the device. On WebAssembly use `browser`, `serve` or `node` with `run` and a folder with `deploy`. Other devices depend on the platform plugin.
- `platforms install SOURCE` installs a plugin directory or ZIP under `~/.plasmabuild/platforms`. `--project` selects the current project's `.plasmabuild/platforms`. `--force` replaces an existing plugin with that ID. Only install trusted code.

## Cache and coordinator

- `cache stats` reports location, size and hits. `cache clear` deletes cached results and outputs. Both accept `--cache-dir DIR` to select a different cache.
- `cache serve` accepts `--bind ADDRESS` (127.0.0.1), `--port N` (8080), `--storage DIR` (local cache's `server` subdirectory), `--max-size SIZE` (for example `200G`) and `--token TOKEN` (defaults to `PLASMABUILD_CACHE_TOKEN`).
- `coordinator start` accepts `--port N` (5051), `--dashboard`, `--dashboard-port N` (5172) and `--cas-path DIR`. `--redis` is accepted and displayed but does not enable Redis persistence. Leave it unset.
- `coordinator status [--address HOST:PORT] [--json]` checks the running service. `coordinator stop` prints instructions. Stop the foreground process with Ctrl+C.
- `agent start` accepts `--coordinator`, `-n, --name`, `-j, --jobs`, `--platforms` and `-w, --work-dir` for display only. It exits with code 1. `agent status` and `agent stop` report that no standalone agent is running.
