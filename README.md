<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/branding/plasmabuild-logo-on-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="assets/branding/plasmabuild-logo-on-light.svg">
  <img alt="PlasmaBuild" src="assets/branding/plasmabuild-logo-on-light.svg" width="520">
</picture>

# PlasmaBuild
**PlasmaBuild** is a customizable C/C++ build system with pure C# rule definitions, incremental and cached builds, and IDE project generation. Distributed execution is under active development.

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
| macOS builds and Xcode projects | Experimental; require host/toolchain validation |
| iOS builds | Experimental; require host/toolchain validation |
| Android builds, APK/App Bundle packaging and adb deployment | Experimental; require host/toolchain validation |
| WebAssembly builds with Emscripten (threads, SIMD, WebGPU), browser `run` and `deploy` ([docs/webassembly.md](docs/webassembly.md)) | Experimental; tested in CI |
| Platform plugins (`PlasmaBuild.Sdk`) | Experimental; the plugin API is versioned |
| Coordinator, dashboard and embedded local agent | Experimental |
| Remote build agents (`agent start`) | Not implemented; the command reports that it is unavailable |

## Quick Start

### Installing PlasmaBuild

Each release publishes these packages, with a `SHA256SUMS.txt`, on the releases page of the repository host (GitHub or Gitea):

| Package | Contents |
|---------|----------|
| `PlasmaBuild-<version>-Windows-x64-Setup.exe` | Per-user installer: the CLI, the Workbench, the coordinator and dashboard, and the Visual Studio extension; adds PlasmaBuild to `PATH` |
| `PlasmaBuild-<version>-Windows-x64.zip` | The same files without an installer |
| `PlasmaBuild-<version>-Linux-x64.tar.gz`, `-Linux-arm64.tar.gz` | The CLI; run `./install.sh` from the extracted folder for a per-user install (`--prefix`, `--uninstall`) |
| `PlasmaBuild-<version>-macOS-arm64.tar.gz`, `-macOS-x64.tar.gz` | The CLI |
| `PlasmaBuild.CLI.<version>.nupkg` | The CLI as a .NET tool |
| `PlasmaBuild.Sdk.<version>.nupkg` | The plugin API for platform plugins (see [docs/plugins.md](docs/plugins.md)) |

Install the .NET tool from a downloaded package, or from a NuGet feed that has it:

```powershell
dotnet tool install --global PlasmaBuild.CLI --prerelease --add-source <folder with the .nupkg>
```

### Building PlasmaBuild

```powershell
# Build and test (PlasmaBuild.CrossPlatform.slnf leaves out the Windows-only projects)
dotnet build PlasmaBuild.sln
dotnet test PlasmaBuild.sln

# Install your build as a global tool
dotnet pack src/PlasmaBuild.CLI -o ./artifacts
dotnet tool install --global --add-source ./artifacts PlasmaBuild.CLI --prerelease
```

`plasmabuild --version` prints the version, which is defined once, in `Directory.Build.props` (`VersionPrefix` and `VersionSuffix`); see [Releases](#releases).

Generated Visual Studio projects prefer `PLASMABUILD_EXECUTABLE`, then `%PLASMA_BUILD_DIR%\plasmabuild.exe`, then the workspace-local `Data\Tools\PlasmaBuild\plasmabuild.exe`, and finally `plasmabuild` from `PATH`.

### Visual Studio Integration

The Windows installer includes the PlasmaBuild Workbench, the CLI, the distributed-build coordinator, its embedded local build agent, the coordinator dashboard, and the Visual Studio extension. It creates **PlasmaBuild** and **PlasmaBuild Coordinator + Local Agent** Start menu entries and offers to launch the Workbench when setup completes. It also configures `PLASMA_BUILD_DIR`, adds PlasmaBuild to the user `PATH`, and offers **Install the PlasmaBuild Visual Studio extension** on its tasks page. When selected, setup opens the bundled `.vsix` with Microsoft's registered VSIX Installer and waits for it to finish. The standard UI handles compatible-instance selection, consent, and diagnostics. Silent installs skip the VSIX by default; pass `/INSTALLVSIX` to install it quietly into every compatible instance. Generated launcher projects carry the target, platform, output, and deployment metadata consumed by the extension.

With **Tools > Options > PlasmaBuild > Build before run** enabled (the default), F5 and Ctrl+F5 always run PlasmaBuild's incremental build before launching. Failed or cancelled builds and missing outputs are never launched. Android builds produce the APK, then Visual Studio handles device selection, deployment, and native debugger attachment.

The portable Windows ZIP also includes `PlasmaBuildUI.exe` (PlasmaUI is linked statically, so only `freetype.dll` and the Visual C++ runtime DLLs sit beside it), and `IDE\VisualStudio\PlasmaBuild.VisualStudio.vsix` for manual installation. Regenerate older solutions when the PlasmaBuild output pane reports `PBVS1006` or incomplete legacy Android metadata.

### Creating a New Project

```powershell
# Generate a new target
plasmabuild generate target MyGame --type Game

# Generate a new module
plasmabuild generate module Core --type Runtime

# Build the project
plasmabuild build
```

### Example Target File (`MyGame.target.cs`)

```csharp
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class MyGameTarget : TargetRules
{
    public MyGameTarget()
    {
        Name = "MyGame";
        Type = TargetType.Game;
        
        SupportedPlatforms.Add(TargetPlatform.Windows);
        SupportedPlatforms.Add(TargetPlatform.Linux);
        
        bUsePCH = true;
        bUseUnityBuilds = true;
        
        ExtraModules.Add("Core");
        ExtraModules.Add("Game");
    }
}
```

### Example Module File (`Core.module.cs`)

```csharp
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class CoreModule : ModuleRules
{
    public CoreModule()
    {
        Name = "Core";
        Type = ModuleType.Runtime;
        
        PublicIncludePaths.Add("Public");
        PrivateIncludePaths.Add("Private");
        
        PublicDependencyModules.Add("Engine");
        
        CppStandard = CppStandard.Cpp20;
    }
}
```

## CLI Commands

| Command | Description |
|---------|-------------|
| `plasmabuild build [target]` | Build a target (`--keep-going`, `--dry-run`, `--result-json`, `--trace`, `--no-cache`) |
| `plasmabuild rebuild [target]` | Clean and rebuild |
| `plasmabuild clean [target]` | Clean build outputs |
| `plasmabuild run [target]` | Build and launch a target for the host platform |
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

The global options `--verbose`, `--quiet` and `--no-color` apply to every command.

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

PlasmaBuildNet enables distributing build actions across multiple machines for faster builds.

### Starting the Coordinator

```powershell
# Start on the main machine
plasmabuild coordinator start --port 5051

# With Redis for state persistence
plasmabuild coordinator start --redis localhost:6379
```

### Starting Agents

Remote build agents are not implemented yet: `plasmabuild agent start` reports that the capability is unavailable, and the coordinator runs actions on its embedded local agent. The command will take this form:

```powershell
# On each build machine
plasmabuild agent start --coordinator 192.168.1.100:5051 --jobs 16
```

### Building with Distribution

```powershell
plasmabuild build MyGame --distribute --coordinator 192.168.1.100:5051
```

## Configuration

### Module Properties

| Property | Description |
|----------|-------------|
| `Name` | Module name |
| `Type` | ModuleType (Runtime, Developer, Editor, ThirdParty) |
| `PCHUsage` | Precompiled header mode |
| `CppStandard` | C++ standard (Cpp17, Cpp20, Cpp23) |
| `PublicIncludePaths` | Public include directories |
| `PrivateIncludePaths` | Private include directories |
| `PublicDependencyModules` | Public module dependencies |
| `PrivateDependencyModules` | Private module dependencies |
| `PublicDefinitions` | Public preprocessor defines |
| `PublicSystemLibraries` | System libraries to link |

### Target Properties

| Property | Description |
|----------|-------------|
| `Name` | Target name |
| `Type` | TargetType (Game, Editor, Client, Server, Program) |
| `SupportedPlatforms` | Platforms to build for |
| `SupportedConfigurations` | Build configurations |
| `bUsePCH` | Enable precompiled headers |
| `bUseUnityBuilds` | Enable unity builds |
| `bUseLTO` | Enable link-time optimization |
| `ExtraModules` | Modules to include |

## Build Configurations

- **Debug**: Full debugging, no optimizations
- **Development**: Debugging + optimizations
- **Release**: Full optimizations (`NDEBUG`), for testing before Shipping
- **Shipping**: Maximum optimizations, no debugging

## Documentation

The documentation site is `docs/index.html`; Markdown pages in `docs/` (such as the [build performance notes](docs/build-performance.md)) become pages of the site. Build the site, with the XML API documentation, into `artifacts/docs-site`:

```bash
dotnet build PlasmaBuild.CrossPlatform.slnf --configuration Release
bash scripts/build-docs-site.sh
```

The Docs workflow uploads the site as the `docs-site` artifact. Set the repository variable `DOCS_PAGES_BRANCH` (for example `pages`) to also publish it from `main` to that branch for a pages server (GitHub Pages or a Gitea pages server); the push uses the `DOCS_DEPLOY_TOKEN` secret or the workflow token.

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

The CI workflow runs on GitHub Actions or Gitea Actions. For a `v*` tag it checks that the tag matches `Directory.Build.props`, builds the NuGet tool package, the Windows installer and ZIP, and the Linux and macOS archives, and publishes them with a `SHA256SUMS.txt` as a release on whichever host runs it (`scripts/publish-release.mjs`), with that version's changelog section as the notes. Versions with a `-` suffix, such as `<major>.<minor>.<patch>-preview.<n>`, are published as prereleases. Running the release job again for the same tag updates the release and replaces assets with the same name.

- **GitHub Actions**: the release goes through the GitHub Releases API, with assets uploaded to `uploads.github.com`. The release job asks for `contents: write`, so the workflow token is enough unless `RELEASE_TOKEN` is set.
- **Gitea Actions**: the release goes through the Gitea release API of the server running the workflow (Forgejo uses the same API).

The script picks GitHub when `GITHUB_API_URL` is set and the server is `github.com`, and Gitea otherwise; `--host github|gitea` overrides that. Check what it would publish without a token:

```bash
node scripts/publish-release.mjs --tag v<version> --assets <folder with the packages> --dry-run
```

| Setting | Kind | Purpose |
|---------|------|---------|
| `RELEASE_TOKEN` | Secret | Token allowed to write releases; defaults to the workflow token |
| `NUGET_API_KEY` | Secret | Also pushes the tool package to nuget.org |
| `CODECOV_TOKEN` | Secret | Uploads coverage to Codecov; coverage stays in the test-result artifacts otherwise |
| `WINDOWS_SIGNING_CERT_BASE64`, `WINDOWS_SIGNING_CERT_PASSWORD` | Secrets | Sign the Windows executables and installer |
| `LINUX_ARM64_RUNNER` | Variable | Runner label for the Linux arm64 build and test job; the job is skipped on Gitea when unset |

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

- .NET 10.0 SDK
- For Windows builds: Visual Studio 2022 or later with the C++ workload
- For Linux and FreeBSD builds: Clang 15+ or GCC
- For Android builds: Android NDK r25+
- For WebAssembly builds: Emscripten 4.0.10+ ([emsdk](https://emscripten.org/docs/getting_started/downloads.html))
- For macOS builds: Xcode or the Command Line Tools (`xcode-select --install`)
- For iOS builds: Xcode 15+ (macOS only)
- To build the Workbench (Windows): the Visual Studio C++ tools and the PlasmaUI submodule (`git submodule update --init --recursive`)

## License

PlasmaBuild is released under the [MIT License](LICENSE).
