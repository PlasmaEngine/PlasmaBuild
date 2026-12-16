# Get started

Install PlasmaBuild, create a project and run your first build. This takes about ten minutes on Windows with Visual Studio already installed.

**PlasmaBuild 1.0.0 is the first stable release.** This branch supports Windows, Linux, FreeBSD and macOS builds. For other platforms, [Platforms](platforms.md) lists what works where.

## What you need

- The Windows, Linux and macOS packages include the runtime and rule compiler. For source builds, the .NET tool or plugin development, install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- A C++ toolchain for the platform you build for. On Windows that is Visual Studio 2022 with the C++ workload. [Platforms](platforms.md#what-each-platform-needs) has the others.

## Install

### Windows installer

The installer is the easiest way to get everything: the CLI, the Workbench desktop app, the Visual Studio extension, and the experimental coordinator with its dashboard.

1. [Download the installer](https://github.com/PlasmaEngine/PlasmaBuild/releases/download/v1.0.0/PlasmaBuild-1.0.0-Windows-x64-Setup.exe) and run it. The default location is `%LOCALAPPDATA%\Programs\PlasmaBuild`. The installer is unsigned. Before running it, compare the SHA-256 hash from `Get-FileHash` with [SHA256SUMS.txt](https://github.com/PlasmaEngine/PlasmaBuild/releases/download/v1.0.0/SHA256SUMS.txt) first.
2. On the tasks page, leave **Install the PlasmaBuild Visual Studio extension** selected if you use Visual Studio.
3. Open a new terminal. The installer adds `plasmabuild` to your `PATH` and sets `PLASMA_BUILD_DIR`, and terminals that were already open do not see the change.

Silent installs skip the Visual Studio extension. Pass `/INSTALLVSIX` to install it into every compatible Visual Studio instance.

### Portable ZIP

The [ZIP](https://github.com/PlasmaEngine/PlasmaBuild/releases/download/v1.0.0/PlasmaBuild-1.0.0-Windows-x64.zip) holds the same files as the installer and changes nothing on your machine. Extract it, then point `PLASMA_BUILD_DIR` at the folder. The Visual Studio extension is inside, at `IDE\VisualStudio\PlasmaBuild.VisualStudio.vsix`.

```powershell
$env:PLASMA_BUILD_DIR = "C:\Tools\PlasmaBuild"
$env:Path = "$env:PLASMA_BUILD_DIR;$env:Path"
```

### Linux

Each release has archives for [Linux x64](https://github.com/PlasmaEngine/PlasmaBuild/releases/download/v1.0.0/PlasmaBuild-1.0.0-Linux-x64.tar.gz) and [Linux arm64](https://github.com/PlasmaEngine/PlasmaBuild/releases/download/v1.0.0/PlasmaBuild-1.0.0-Linux-arm64.tar.gz). Extract the archive and run its install script. It installs for your user, links `plasmabuild` into `~/.local/bin` and needs no root access.

```sh
./install.sh
# Other locations, or removal:
./install.sh --prefix ~/tools/PlasmaBuild --bin-dir ~/bin
./install.sh --prefix ~/tools/PlasmaBuild --bin-dir ~/bin --uninstall
```

The default prefix is `${XDG_DATA_HOME:-$HOME/.local/share}/PlasmaBuild`. Open a new shell after installation. Pass `--no-modify-path` to manage PATH yourself. To remove a default install, run `./install.sh --uninstall` from the extracted archive.

### .NET tool

Download [the CLI package](https://github.com/PlasmaEngine/PlasmaBuild/releases/download/v1.0.0/PlasmaBuild.CLI.1.0.0.nupkg) and run this command in its folder.

```sh
dotnet tool install --global PlasmaBuild.CLI --add-source .
```

### macOS

Install full Xcode and check `xcodebuild -version` and `xcrun --sdk macosx --show-sdk-path`. If multiple copies are installed, set `DEVELOPER_DIR` to the desired Xcode Developer directory.

Choose the [release archive](https://github.com/PlasmaEngine/PlasmaBuild/releases) ending in `macOS-arm64.tar.gz` for Apple Silicon or `macOS-x64.tar.gz` for Intel. Compare `shasum -a 256` on the download with the release checksum. Extract it and run these commands inside the extracted folder.

```sh
./install.sh
export PATH="$HOME/.local/bin:$PATH"
plasmabuild platforms list
```

Add the export to `~/.zshrc` to keep it across shells. The installer places the CLI in `~/Library/Application Support/PlasmaBuild/CLI`. Run the new archive’s installer to upgrade. To remove it, run `"$HOME/Library/Application Support/PlasmaBuild/CLI/install.sh" --uninstall`.

The Mac archives were added after the original 1.0.0 tag. Verify them against `SHA256SUMS-macOS.txt`. If a download is unavailable or macOS blocks an unsigned build, use the .NET 10 SDK and run `dotnet build PlasmaBuild.CrossPlatform.slnf -c Release` from the repository root. Add `$PWD/src/PlasmaBuild.CLI/bin/Release/net10.0` to PATH from there.

### Check the install

```sh
plasmabuild --version
plasmabuild info
```

`plasmabuild info` shows the toolchains and SDKs PlasmaBuild found. If your compiler is missing from that list, fix that before you build.

## Create a project

Start in a directory where you want to create a new folder called Hello.

```sh
plasmabuild create project Hello --template console
cd Hello
```

The console template includes a runnable C++ entry point. The game template still needs a `main` function. Both targets include Windows and Mac. For Linux or FreeBSD, add `SupportedPlatforms.Add(TargetPlatform.Linux);` or `SupportedPlatforms.Add(TargetPlatform.FreeBSD);` in `Hello.target.cs`.

## Build and run

```sh
plasmabuild build Hello
plasmabuild run Hello
plasmabuild build Hello
plasmabuild explain Hello
plasmabuild generate compile-commands --target Hello
```

Look for “Hello from PlasmaBuild”. On Windows x64 the default output is `Binaries/Windows_Development/Hello.exe`. The second build should compile and link nothing. The last command writes `compile_commands.json`. If the linker reports LNK1561, check that you saved the entry point. See [Troubleshooting](troubleshooting.md) for other errors.

## Project layout

A larger project might look like this. PlasmaBuild finds rule files by name, subject to [discovery and ignore rules](project-settings.md#ignore-directories).

```text
MyProject/
├─ MyProject.workspace.cs
├─ MyGame.target.cs
├─ Source/
│  ├─ Core/
│  │  ├─ Core.module.cs
│  │  ├─ Public/
│  │  └─ Private/
│  └─ Game/
│     ├─ Game.module.cs
│     ├─ Public/
│     └─ Private/
├─ Intermediate/        generated
└─ Binaries/            build outputs
```

| File | What it describes |
| --- | --- |
| `*.module.cs` | One compile unit: its sources, include paths, definitions and dependencies. |
| `*.target.cs` | What gets produced: an executable or library, its platforms and its modules. |
| `*.workspace.cs` | The targets that appear together in one generated IDE solution. |
| `*.pb.cs` | C# helpers shared by your rule files. |

Keep a module's public headers under `Public` and its implementation under `Private`.

## Open it in your IDE

```sh
plasmabuild generate list
plasmabuild generate project --ide vs2022 --target Hello
```

On Windows, open `Hello.sln`. On Mac, run `plasmabuild generate workspace` and open `Hello.xcworkspace`. For VS Code on other hosts, use `plasmabuild generate project --ide vscode --target Hello` and open `Hello.code-workspace`.

Use `vs2019`, `vs2022`, `vs2026`, `vscode`, `rider`, `cmake` or `xcode`. [IDEs and the Workbench](ide.md) covers each one.

## Where to go next

### Write rules

- [Rule files](rules.md) — Follow a two-target project from source to solution.
- [Modules](modules.md) — Add code, headers and dependencies.
- [Targets](targets.md) — Build executables and libraries.
- [Workspaces](workspaces.md) — Group targets in an IDE solution.
- [Project settings](project-settings.md) — Share helpers and control rule discovery.

### Configure builds

- [Build context](build-context.md) — Vary settings by platform and configuration.
- [Build steps](build-steps.md) — Run incremental commands.
- [Runtime files](runtime-files.md) — Copy assets beside the program.
- [Platform and packaging settings](platform-settings.md) — Configure platform outputs.
- [Rule API reference](rule-reference.md) — Look up properties by class.

### Build and run

- [CLI reference](cli.md) — Look up commands and options.
- [How builds run](builds.md) — Understand the action graph and cache.
- [Native build performance](build-performance.md) — Measure PCH, unity builds and caching.
- [IDEs and the Workbench](ide.md) — Generate projects for your editor.
- [Workbench](operations.md) — Open projects, monitor builds and replay logs.
- [Local and shared cache](cache.md) — Reuse build outputs across machines.
- [Coordinator and dashboard](coordinator.md) — Start a local agent and monitor jobs.

### Platforms

- [Platforms](platforms.md) — Check toolchains and support status.
- [macOS builds](macos-support-plan.md) — Build universal applications and test CLI archives.
- [Platform and SDK selection](sdks.md) — Select an architecture and compiler.
- [Device builds](devices.md) — Deploy to Android or a browser.
- [WebAssembly](webassembly.md) — Set up Emscripten and run in the browser.
- [Platform plugins](plugins.md) — Install or build an SDK plugin.

### Help

- [Troubleshooting](troubleshooting.md) — Resolve common problems.
- [Diagnostic codes](diagnostics.md) — Find a fix by code.
