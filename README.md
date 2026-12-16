<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/branding/plasmabuild-logo-on-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="assets/branding/plasmabuild-logo-on-light.svg">
  <img alt="PlasmaBuild" src="assets/branding/plasmabuild-logo-on-light.svg" width="520">
</picture>

# PlasmaBuild
**PlasmaBuild** is a customizable C/C++ build system with pure C# rule definitions, incremental and cached builds, and IDE project generation. Distributed execution is under active development.

[Get started and browse the guides](docs/README.md) · [CLI reference](docs/cli.md) · [Rule API](docs/rule-reference.md) · [Troubleshooting](docs/troubleshooting.md)

## Features

- **Pure C# Build Rules**: Define modules, targets and workspaces with C# classes (`*.module.cs`, `*.target.cs`, `*.workspace.cs`) and shared helper code in `*.pb.cs` files; rule errors are reported as `path(line,col)`
- **Cross-Platform Support**: Build for Windows, Linux, FreeBSD, macOS, iOS, Android and WebAssembly (browsers), and add platforms with plugins built on the `PlasmaBuild.Sdk` package
- **Incremental and Cached Builds**: Source, header, rule and response-file change detection, plus a per-user build cache and a shared HTTP cache that restore outputs across clean builds and checkouts
- **Build Optimizations**: Parallel execution with critical-path scheduling, precompiled headers, unity builds with a collision checker, LTO, PGO and sanitizers
- **IDE Integration**: Visual Studio (with an extension), Rider, VS Code, CMake and Xcode projects and compilation databases
- **Tools**: A command-line interface, the PlasmaBuild Workbench and build reports (`--result-json`, `--trace`, `explain`)

## Capability Status

| Capability | Status |
|------------|--------|
| C# rules, local builds and incremental builds | Supported |
| Windows builds (MSVC, clang-cl) | Supported |
| Visual Studio, Rider, VS Code, CMake and compilation-database generation | Supported |
| Visual Studio extension and PlasmaBuild Workbench | Supported (Windows) |
| Build cache (per-user, and shared over HTTP with `cache serve`) | Supported |
| Precompiled headers, unity builds and parallel target builds | Supported |
| Linux and FreeBSD builds (Clang, GCC) | Supported; Linux builds are tested in CI |
| macOS CLI and Xcode builds | Supported on Apple Silicon with full Xcode. Intel host validation pending |
| iOS builds | Experimental; require host/toolchain validation |
| Android builds, APK/App Bundle packaging and adb deployment | Experimental; require host/toolchain validation |
| WebAssembly builds with Emscripten (threads, SIMD, WebGPU), browser `run` and `deploy` ([docs/webassembly.md](docs/webassembly.md)) | Experimental; tested in CI |
| Platform plugins (`PlasmaBuild.Sdk`) | Experimental; the plugin API is versioned |
| Coordinator, dashboard and embedded local agent | Experimental |
| Remote build agents (`agent start`) | Not implemented; the command reports that it is unavailable |

## Quick Start

The Windows, Linux and macOS release binaries are self-contained. Install a native compiler. Use the .NET 10 SDK for source builds, .NET tool installation or plugin development. On Windows install Visual Studio 2022 or later with Desktop development with C++ and the Windows SDK. On Linux install Clang or GCC with development headers.

The [CLI reference](docs/cli.md), [rule API](docs/rule-reference.md), [Workbench](docs/operations.md) and [diagnostic index](docs/diagnostics.md) cover the steps after your first build.

### Installing PlasmaBuild

Each release publishes these packages, with a `SHA256SUMS.txt`, on the [GitHub releases page](https://github.com/PlasmaEngine/PlasmaBuild/releases):

| Package | Contents |
|---------|----------|
| `PlasmaBuild-<version>-Windows-x64-Setup.exe` | Per-user installer: the CLI, the Workbench, the coordinator and dashboard, and the Visual Studio extension; adds PlasmaBuild to `PATH` |
| `PlasmaBuild-<version>-Windows-x64.zip` | The same files without an installer |
| `PlasmaBuild-<version>-Linux-x64.tar.gz`, `-Linux-arm64.tar.gz` | The CLI; run `./install.sh` from the extracted folder for a per-user install (`--prefix`, `--uninstall`) |
| `PlasmaBuild-<version>-macOS-arm64.tar.gz`, `-macOS-x64.tar.gz` | Self-contained CLI and per-user `install.sh`. Choose arm64 for Apple Silicon. |
| `PlasmaBuild.CLI.<version>.nupkg` | The CLI as a .NET tool |
| `PlasmaBuild.Sdk.<version>.nupkg` | The plugin API for platform plugins (see [docs/plugins.md](docs/plugins.md)) |

The Mac archives added to v1.0.0 use `SHA256SUMS-macOS.txt`. For Mac setup and the source build fallback, see [macOS installation](docs/README.md#macos). The Windows packages are not code-signed, so Windows SmartScreen may warn before running them; check the download against `SHA256SUMS.txt`.

Install the .NET tool from a downloaded package, or from a NuGet feed that has it:

```powershell
# From the folder containing the downloaded CLI package
dotnet tool install --global PlasmaBuild.CLI --add-source .
```

The Windows installer defaults to `%LOCALAPPDATA%\Programs\PlasmaBuild`. For the ZIP add the extracted directory to `PATH` and set `PLASMA_BUILD_DIR` to it. On Linux the default installation goes under `${XDG_DATA_HOME:-$HOME/.local/share}/PlasmaBuild` with a link in `~/.local/bin`. The script updates shell profiles unless you use `--no-modify-path`. In that case add the link directory to `PATH` yourself. Use the same `--prefix` and `--bin-dir` when uninstalling a custom installation. Open a fresh terminal and run `plasmabuild --version`, `plasmabuild info` and `plasmabuild platforms list`.

### Building PlasmaBuild

```powershell
# From the repository root, without Windows-only projects
dotnet build PlasmaBuild.CrossPlatform.slnf
dotnet test PlasmaBuild.CrossPlatform.slnf

# Install your build as a global tool
dotnet pack src/PlasmaBuild.CLI -o ./artifacts
dotnet tool install --global --add-source ./artifacts PlasmaBuild.CLI
```

`plasmabuild --version` prints the version, which is defined once, in `Directory.Build.props` (`VersionPrefix` and `VersionSuffix`); see [Releases](#releases).

Generated Visual Studio projects prefer `PLASMABUILD_EXECUTABLE`, then `%PLASMA_BUILD_DIR%\plasmabuild.exe`, then the workspace-local `Data\Tools\PlasmaBuild\plasmabuild.exe`, and finally `plasmabuild` from `PATH`.

### Visual Studio Integration

The Windows installer includes the PlasmaBuild Workbench, the CLI, the distributed-build coordinator, its embedded local build agent, the coordinator dashboard, and the Visual Studio extension. It creates **PlasmaBuild** and **PlasmaBuild Coordinator + Local Agent** Start menu entries and offers to launch the Workbench when setup completes. It also configures `PLASMA_BUILD_DIR`, adds PlasmaBuild to the user `PATH`, and offers **Install the PlasmaBuild Visual Studio extension** on its tasks page. When selected, setup opens the bundled `.vsix` with Microsoft's registered VSIX Installer and waits for it to finish. The standard UI handles compatible-instance selection, consent, and diagnostics. Silent installs skip the VSIX by default; pass `/INSTALLVSIX` to install it quietly into every compatible instance. Generated launcher projects carry the target, platform, output, and deployment metadata consumed by the extension.

With **Tools > Options > PlasmaBuild > Build before run** enabled (the default), F5 and Ctrl+F5 always run PlasmaBuild's incremental build before launching. Failed or cancelled builds and missing outputs are never launched. Android builds produce the APK, then Visual Studio handles device selection, deployment, and native debugger attachment.

The portable Windows ZIP also includes `PlasmaBuildUI.exe` (PlasmaUI is linked statically, so only `freetype.dll` and the Visual C++ runtime DLLs sit beside it), and `IDE\VisualStudio\PlasmaBuild.VisualStudio.vsix` for manual installation. Regenerate older solutions when the PlasmaBuild output pane reports `PBVS1006` or incomplete legacy Android metadata.

### Creating a New Project

From a folder where you want a new project, run

```shell
plasmabuild create project Hello --template console
cd Hello
```

The console template includes a runnable C++ entry point. The game template still needs a `main` function. Both targets include Windows and Mac. For Linux or FreeBSD, add `SupportedPlatforms.Add(TargetPlatform.Linux);` or `SupportedPlatforms.Add(TargetPlatform.FreeBSD);` in `Hello.target.cs`.

```shell
plasmabuild build Hello
plasmabuild run Hello
plasmabuild build Hello
plasmabuild explain Hello
plasmabuild generate compile-commands --target Hello
```

Look for `Hello from PlasmaBuild`, then zero compiled and linked actions on the second build. The default Windows x64 Development executable is `Binaries/Windows_Development/Hello.exe`. The last command writes `compile_commands.json`. On macOS, run `plasmabuild generate workspace` and open `Hello.xcworkspace`. On Windows, run `plasmabuild generate project --ide vs2022 --target Hello` and open `Hello.sln`. See the [rule examples](docs/rules.md) to extend the generated files.

## CLI Commands

| Command | Description |
|---------|-------------|
| `plasmabuild build [target]` | Build a target (`--keep-going`, `--dry-run`, `--result-json`, `--trace`, `--no-cache`) |
| `plasmabuild rebuild [target]` | Clean and rebuild |
| `plasmabuild clean [target]` | Clean build outputs |
| `plasmabuild run [target]` | Launch an existing build on the host or a supported device |
| `plasmabuild deploy [target]` | Deploy a build (`--output` copies a host build) |
| `plasmabuild explain [target]` | Show which actions would run and why, without building |
| `plasmabuild generate project` / `generate workspace` | Generate IDE project files (`--ide vs2022`, `vs2026`, `rider`, `vscode`, `cmake`, `xcode`) |
| `plasmabuild generate compile-commands` | Generate a clang-compatible compilation database |
| `plasmabuild generate list` | List the generators, the files each writes and whether it can run on this machine (`--json` for tools) |
| `plasmabuild create project` / `module` / `target` / `workspace` | Create a starter project or rules |
| `plasmabuild inspect` | Inspect workspaces, targets and modules |
| `plasmabuild platforms list` / `install` | List platforms and their SDK state, and install platform plugins |
| `plasmabuild unity check` | Report clashing file-local names in unity batches |
| `plasmabuild cache stats` / `clear` / `serve` | Inspect or clear the build cache, or serve a shared HTTP cache |
| `plasmabuild coordinator start` | Start the experimental coordinator |
| `plasmabuild agent start` | Report that remote build agents are not available yet |
| `plasmabuild info` | Show system and toolchain information |

The global options `--verbose`, `--quiet`, `--no-color` and `--sdk-root` apply to every command.

### Build Options

```powershell
plasmabuild build MyGame --platform Windows --configuration Shipping --jobs 16
```

### Compilation Database

Generate `compile_commands.json` for clangd-based editors and analysis tools:

```powershell
plasmabuild generate compile-commands --workspace MyGame --platform Windows --configuration Development
```

Use `--target` for a single target, `--arch` to select an architecture, or `--output` to choose another file location. The project root is the default output directory.

### Rider

Generate a Rider project with PlasmaBuild as the compilation backend:

```powershell
plasmabuild generate project --ide rider --target MyGame
```

Rider uses the generated CMake project for indexing, navigation, code completion, and run metadata. Its Build, Rebuild, Clean, and Run targets delegate to PlasmaBuild and forward the active Debug, Development, Release, or Shipping configuration. Use `--ide cmake` when a native CMake build is required instead.

## Architecture

```
PlasmaBuild/
├── src/
│   ├── PlasmaBuild.Core/           # Core build logic
│   │   ├── Configuration/   # Enums, BuildContext
│   │   ├── Rules/           # ModuleRules, TargetRules, RuleCompiler
│   │   ├── Graph/           # Action graph, DAG processing
│   │   └── Interfaces/      # Abstractions for toolchains, caching
│   │
│   ├── PlasmaBuild.Platforms/      # Platform-specific toolchains
│   │   ├── Windows/         # MSVC toolchain
│   │   ├── Unix/            # Clang for Linux/FreeBSD
│   │   ├── Android/         # NDK toolchain
│   │   └── Apple/           # macOS and iOS toolchains
│   │
│   ├── PlasmaBuild.Distributed/    # PlasmaBuildNet distributed build system
│   │   ├── Protos/          # gRPC service definitions
│   │   ├── Coordinator/     # Centralized job scheduler
│   │   ├── CAS/             # Content-addressable storage
│   │   └── Cache/           # Action result caching
│   │
│   ├── PlasmaBuild.Executors/      # Build execution strategies
│   │   ├── LocalExecutor    # Single-threaded execution
│   │   ├── ParallelExecutor # Multi-threaded local execution
│   │   └── HybridExecutor   # Local + distributed execution
│   │
│   ├── PlasmaBuild.Optimizations/  # Build optimizations
│   │   └── UnityBuildGenerator
│   │
│   ├── PlasmaBuild.CLI/            # Command-line interface
│   ├── PlasmaBuild.Sdk/            # Platform plugin API package
│   ├── PlasmaBuild.Workbench/      # PlasmaBuild Workbench (PlasmaUI, built by PlasmaBuild)
│   ├── PlasmaBuild.VisualStudio/   # Visual Studio extension
│   └── PlasmaBuildNet.Dashboard/   # Coordinator dashboard
│
└── examples/
    └── ExampleGame/         # Example project
```

## Distributed Builds (PlasmaBuildNet)

The experimental coordinator runs an embedded agent on this computer. Start `plasmabuild coordinator start --dashboard` in one terminal. In another, check `plasmabuild coordinator status`, then run `plasmabuild build Hello --distribute` from the project. Open http://127.0.0.1:5172/ and stop the coordinator with Ctrl+C. Separate remote agents are unavailable. For sharing outputs between machines use the [HTTP cache](docs/cache.md).

## Configuration

Use [modules](docs/modules.md), [targets](docs/targets.md) and [workspaces](docs/workspaces.md) to extend the example. The [rule API reference](docs/rule-reference.md) links to build context, build steps, packaging and project settings. The [SDK guide](docs/sdks.md) covers environment variables and SDK selection.

## Build Configurations

- **Debug**: Full debugging, no optimizations
- **Development**: Debugging + optimizations
- **Release**: Full optimizations (`NDEBUG`), for testing before Shipping
- **Shipping**: Optimized for distribution. Debug information depends on toolchain and target settings.

## Documentation

Edit the [Markdown guides](docs/README.md) here on GitHub. Both documentation sites use these files. To add a page, create `docs/topic-name.md` with a plain text level-one title and add a list item starting with its Markdown link under a group in [Where to go next](docs/README.md#where-to-go-next). The groups, labels and order drive both sidebars. Use relative Markdown links such as `[Builds](builds.md#measurements)`. Keep headings stable for bookmarks.

With Bash, Node.js 20 or later and npm installed, run `bash scripts/build-docs-site.sh --skip-api` to render the guides and check their links. Open `artifacts/docs-site/docs/index.html` to preview them. The source `docs/index.html` supplies the layout. To include the XML API reference, build first.

```bash
dotnet build PlasmaBuild.CrossPlatform.slnf --configuration Release
bash scripts/build-docs-site.sh
```

The Docs workflow uploads the site as the `docs-site` artifact. Website maintainers import `articles.json` from a reviewed build of that artifact to refresh plasmabuild.com. This step is separate from GitHub Pages. Set the repository variable `DOCS_PAGES_BRANCH` (for example `pages`) to publish from `main` to that branch using `DOCS_DEPLOY_TOKEN` or the workflow token.

## Releases

The version is defined once, in `Directory.Build.props` (`VersionPrefix` and `VersionSuffix`). The CLI package, every assembly, the Visual Studio extension (`VersionPrefix.N` for `preview.N`), the Windows installer and the Linux archive take it from there. Read it with:

```powershell
dotnet msbuild src/PlasmaBuild.CLI/PlasmaBuild.CLI.csproj -getProperty:Version
```

The docs site shows the same version (`scripts/build-docs-site.sh` fills it in), and `ProductVersionTests` fails CI when the CLI, the Visual Studio extension, the installer build or a version written in the docs and samples disagrees with it.

Build the packages locally with `scripts/Build-WindowsInstaller.ps1` (needs the PlasmaUI submodule, the Visual Studio C++ tools and Inno Setup 6) and `scripts/package-linux.sh`.

To release:

1. Set `VersionSuffix` (or `VersionPrefix`) in `Directory.Build.props` to the release version.
2. Run `./scripts/New-ChangelogDraft.ps1 -Update` to add the commits since the last release to `[Unreleased]` in `CHANGELOG.md`, edit the entries by hand, then rename `[Unreleased]` to the version and date and start a new empty `[Unreleased]` section.
3. Commit, then push the tag: `git tag v<version> && git push origin v<version>`, where `<version>` is the output of the command above.

The CI workflow runs on GitHub Actions. For a `v*` tag it checks that the tag matches `Directory.Build.props`, builds the NuGet tool package, the Windows installer and ZIP, and the Linux and macOS archives, and publishes them with a `SHA256SUMS.txt` as a GitHub release (`scripts/publish-release.mjs`), with that version's changelog section as the notes. Versions with a `-` suffix, such as `<major>.<minor>.<patch>-preview.<n>`, are published as prereleases. Running the release job again for the same tag updates the release and replaces assets with the same name.

### macOS release checks

Run `bash scripts/package-macos.sh osx-arm64`, then `bash scripts/tests/test-macos.sh artifacts/installer/PlasmaBuild-<version>-macOS-arm64.tar.gz` with the actual filename. Repeat with `osx-x64` and the x64 archive on a Mac that can execute Intel binaries. CI exercises the arm64 archive on macOS and tests both archives on release tags.

For signed releases set `MAC_RELEASE_RUNNER` to a trusted Apple Silicon runner label with Xcode, Rosetta, an unlocked signing keychain and a stored notarytool profile. Set the repository variables `MAC_SIGN_IDENTITY` and `MAC_NOTARY_PROFILE` to the Developer ID Application identity and profile names. Use the same two environment variables locally. The packager signs the native binaries and requires notarization acceptance when configured. Leaving both unset produces archives without Developer ID signing or notarization. Verify the downloaded package on a clean Mac before announcing a signed release.

The release goes through the GitHub Releases API, with assets uploaded to `uploads.github.com`. The release job asks for `contents: write`, so the workflow token is enough unless `RELEASE_TOKEN` is set. To publish by hand, build the packages into one folder and run the script with `RELEASE_TOKEN` (or `GITHUB_TOKEN`) set and `--repository PlasmaEngine/PlasmaBuild`. Check what it would publish without a token:

```bash
node scripts/publish-release.mjs --tag v<version> --assets <folder with the packages> --dry-run
```

| Setting | Kind | Purpose |
|---------|------|---------|
| `RELEASE_TOKEN` | Secret | Token allowed to write releases; defaults to the workflow token |
| `NUGET_API_KEY` | Secret | Also pushes the tool package to nuget.org |
| `CODECOV_TOKEN` | Secret | Uploads coverage to Codecov; coverage stays in the test-result artifacts otherwise |
| `WINDOWS_SIGNING_CERT_BASE64`, `WINDOWS_SIGNING_CERT_PASSWORD` | Secrets | Sign the Windows executables and installer |
| `LINUX_ARM64_RUNNER` | Variable | Runner label for the Linux arm64 build and test job; defaults to the hosted `ubuntu-24.04-arm` runner |

## Updating an Engine Snapshot

An engine that embeds PlasmaBuild keeps a source snapshot in `Utilities/PlasmaBuild`, described by `Utilities/PlasmaBuild/UPSTREAM.json` (the Plasma.Build `commit` it was taken from and the `includedProjects` it contains). `scripts/Sync-Engine.ps1` updates it from this repository:

```powershell
./scripts/Sync-Engine.ps1 -EnginePath ../PlasmaEngine -WhatIf            # show what would change
./scripts/Sync-Engine.ps1 -EnginePath ../PlasmaEngine                    # sync to HEAD
./scripts/Sync-Engine.ps1 -EnginePath ../PlasmaEngine -Ref v<version> -RefreshPrebuilt
```

On Linux and macOS, `scripts/sync-engine.sh --engine-path PATH [--ref REF] [--what-if] [--force] [--refresh-prebuilt]` runs the same script with PowerShell 7.

- The script first compares the snapshot with the recorded commit and stops if the engine changed, added or deleted files since then. Changes that the new upstream version already contains do not count. `-Force` overwrites the rest; carry engine fixes upstream first.
- It copies the included `src/` projects and the root files (`Directory.Build.props`, `Directory.Packages.props`, `README.md` and the branding icons the CLI embeds, or the `includedFiles` list in `UPSTREAM.json`), deletes snapshot files that are gone upstream, and sets `commit` in `UPSTREAM.json`.
- It keeps the engine's own files: `global.json`, `NuGet.Config`, `packages.lock.json`, `*-sdk.json`, `.gitignore`, `Directory.Build.local.props`, `UPSTREAM.json`, `bin/` and `obj/`, and any patterns in the `preservedFiles` list of `UPSTREAM.json`. Put engine-specific MSBuild settings, such as `RuntimeIdentifiers` for lock files, in `Directory.Build.local.props`; `Directory.Build.props` imports it when it exists.
- `-RefreshPrebuilt` also builds the Windows installer (on Windows) and the Linux x64 archive from this checkout and copies them to the engine's `Data/Tools/Precompiled` as `PlasmaBuild-Windows-x64-Setup.exe` and `PlasmaBuild-Linux-x64.tar.gz`. The checkout must be clean and at `-Ref`, unless `-Force`.

`scripts/tests/Test-SyncEngine.ps1` tests the script against temporary repositories.

## Requirements

- .NET 10 SDK for source builds, .NET tool installation or plugin development
- For Windows builds: Visual Studio 2022 or later with the C++ workload
- For Linux and FreeBSD builds: Clang 15+ or GCC
- For Android builds: Android NDK r25+
- For WebAssembly builds: Emscripten 4.0.10+ ([emsdk](https://emscripten.org/docs/getting_started/downloads.html))
- For macOS builds, install full Xcode and check `xcrun --sdk macosx --show-sdk-path`.
- For iOS builds: Xcode 15+ (macOS only)
- To build the Workbench (Windows): the Visual Studio C++ tools and the PlasmaUI submodule (`git submodule update --init --recursive`)

## License

PlasmaBuild is released under the [MIT License](LICENSE).
