# Changelog

All notable changes to PlasmaBuild are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). The version is defined in `Directory.Build.props`.

Commit subjects carry a prefix that decides whether they get an entry: `!F` (feature) goes under Added or
Changed, `!B` (bug fix) under Fixed, `!R` (refactor) under Changed when users notice it, and `!N` gets no entry.
`scripts/New-ChangelogDraft.ps1` drafts entries from those prefixes, with unprefixed subjects under Other; `-Update`
adds the commits since its last run to `[Unreleased]`. Reword and sort the entries by hand before a release.

To release, rename `[Unreleased]` to the version and date, add an empty `[Unreleased]` section above it, and push
the tag `v<version>`; the release workflow publishes that section as the release notes.

## [Unreleased]

### Added

- macOS CLI archives for arm64 and x64, a per-user installer and native build checks. New console projects include a runnable entry point and Mac target support.

### Fixed

- Xcode schemes resolve external targets and pass build arguments correctly. Mac target cleanup includes app bundles and debug symbols.
- Targets declared in a rule file with another name, such as several targets sharing `Tools.target.cs`, can be built by name again.
- Cached Unix executables retain owner execute permission after a rebuild.

## [1.0.0] - 2026-12-12

The first stable release, under the MIT License. It ships the Windows installer and ZIP (the CLI, the Workbench, the
coordinator and dashboard, and the Visual Studio extension), Linux x64 and arm64 archives, and the CLI and SDK NuGet
packages. Unsigned macOS archives were added after tagging, with checksums in `SHA256SUMS-macOS.txt`. The Windows packages are not code-signed, so
SmartScreen may warn; check downloads against `SHA256SUMS.txt`.

### Added

- WebAssembly platform (`--platform WebAssembly`, architecture `Wasm32`) built with Emscripten 4.0.10 or newer,
  found through `EMSDK`, `EMSCRIPTEN`, `PATH`, the AutoSDK tree or the usual install folders. Defaults suit games:
  threads with `main()` on a worker, SIMD, WebGPU (emdawnwebgpu), mimalloc, WebAssembly exceptions and
  link-time optimization in Shipping; targets
  change them with `WebAssemblySettings` (memory, WebGL 2, preloaded files, HTML page, ES module output, exports,
  JSPI/Asyncify) and modules add JavaScript libraries. Shared library targets and modular links report PB1014.
- `run -p WebAssembly` serves a build with cross-origin isolation and opens it in the browser (`--device serve`
  only serves, `--device node` runs it with Node.js), and `deploy --output` copies it with Brotli copies and example
  server configuration. `deploy --output` now reaches platform deployers.
- Shipping WebAssembly builds use a browser-only JavaScript loader (`-sENVIRONMENT=web,worker`), so
  `run --device node` reports PB3016 for them. An Emscripten without `emscripten-version.txt` takes its version from
  `emcc --version`, and one whose `em++ --cflags` fails compiles through `em++`.
- Visual Studio solutions get a `WebAssembly-Wasm32` platform whose F5 runs the program in the browser, and VS Code
  configurations get WebAssembly IntelliSense and launch entries.
- The tag-triggered release job publishes to GitHub Releases (prerelease for versions with a suffix, the changelog
  section as notes, assets replaced on a rerun).

### Changed

- PlasmaBuild is licensed under the MIT License; the CLI and SDK packages carry the licence expression and link the
  GitHub repository.
- Releases, CI and the docs workflow target GitHub only.

### Removed

- Gitea support: `scripts/publish-release.mjs` no longer has a Gitea client or the `--host` and `--server` options.

## [0.1.0-preview.32] - 2026-12-09

### Added

- Build cache: compile, PCH, link and archive actions restore their outputs, side outputs and dependency files
  from a per-user cache across clean builds and checkouts (`--no-cache`, `cache stats`, `cache clear`,
  `PLASMABUILD_CACHE_DIR`). `cache serve` runs a shared HTTP cache speaking the Bazel remote cache protocol, used with
  `--remote-cache` and `--remote-cache-read-only` (token in `PLASMABUILD_CACHE_TOKEN`).
- `--keep-going` (`-k`) on build and rebuild builds every action and target that does not depend on a failure.
- Scheduling learns action durations from previous builds and starts the longest chain first.
- Build reports: `--result-json`, `--trace` (Chrome trace format) and a `buildResult` event; `--dry-run` and
  `plasmabuild explain` show which actions would run and why.
- `run` launches, and `deploy --output` copies, builds for the host platform (application arguments after `--`,
  `--working-directory`, `--monolithic`).
- A `clang` diagnostics format for IDEs; Xcode shows compiler warnings in the issue navigator.
- `plasmabuild.json` can require a minimum PlasmaBuild version (`minimumVersion`), checked before rules compile.
- Target settings and build/rebuild options for sanitizers, link-time optimization, profile-guided optimization and
  coverage (`--sanitize`, `--lto`, `--pgo`, `--coverage`); combinations a toolchain cannot build are reported as
  PB1011.
- Windows: clang-cl, lld-link and llvm-lib with the MSVC headers and libraries
  (`PLASMABUILD_WINDOWS_COMPILER=clang-cl`); native ARM64 MSVC host tools; `.rc` resource scripts compiled with
  rc.exe and linked into executables and DLLs; subsystem and static C runtime (`/MT`, `/MTd`) through
  `WindowsSettings`.
- macOS: dsymutil after links with debug information, `.app` bundles and universal arm64/x86_64 binaries through
  `MacSettings`, and libtool archives.
- Modules build assembly sources: MASM or armasm64 on Windows, and the Clang or GCC driver for `.S` and `.s`.
- `ModuleRules.AdditionalSourceDirectories` compiles extra source roots with platform-folder filtering.
- `RuntimeDependencies` stage files, directories and globs next to the target output as incremental copy actions;
  monolithic targets also stage the runtime files of the targets and modules they absorb.
- Target dependencies are inferred from module dependencies (`InferTargetDependencies` opts out), and dependency
  cycles name the modules involved.
- Modules inherit the target's C++ standard and warning defaults; `MaxParallelActions` and
  `EnableDistributedBuild` set the job count and distribution defaults.
- Targets that compile a module with the same settings share its objects; a PB5201 warning lists the settings when
  they differ.
- Unity batches stay stable when files leave them, and a collision checker reports clashing file-local names during
  builds and through `plasmabuild unity check`.
- Builds for a non-default architecture use their own folders, such as `Windows_ARM64_Development`.
- Rules read the toolchain's compiler, linker, assembler and SDK paths through `BuildContext.Toolchain`.
- Rule discovery honours `.plasmabuildignore`, and rule compile errors are reported as
  `path(line,col): error CODE: message`.
- Platform plugins: the plugin API ships as the versioned `PlasmaBuild.Sdk` NuGet package, plugins can live in a
  project's `Platforms/*/PlasmaBuild` folders, and platforms can add packaging steps after the link. See
  `docs/plugins.md` and the sample plugin.
- Android: signed APKs and App Bundles, deploy and run with adb, and `AndroidMinSdkVersion` on targets (packages
  default their minimum API level to it).
- Linux, FreeBSD and Android shared libraries record their file name as `SONAME` (`WriteSoname` opts out).
- `platforms list --json`; the Workbench generate page lists the CLI's platforms with their SDK state.
- `generate list` shows every project file generator with the files it writes and whether it can run on this
  machine; `--json` also gives tools the arguments that run each one.
- The Workbench has a Project files sheet (`Ctrl+Shift+G`, the Build menu, the project menu and the command palette)
  that generates for every generator the CLI lists: Visual Studio 2026, 2022 and 2019, VS Code, Rider, CMake, Xcode
  and `compile_commands.json`. Tick several to generate them one after another; each row shows where its files land
  with buttons to open them or their folder, whether they are up to date, and what the CLI said when it failed. A
  generator this PC cannot run is listed with the reason. Open in IDE offers the same IDEs.
- The Workbench's source pane colours C, C++, shader, C# and JSON files: keywords, types, strings, numbers, comments
  and preprocessor lines.
- VS Code settings come from a generator that detects the compiler and SDK and merges into existing files.
- Mac platform: Apple Clang toolchain with macOS SDK detection through `xcrun`, Xcode project generation, and
  Objective-C (`.m`) and Objective-C++ (`.mm`) sources.
- C# modules can target .NET 10 and C# 14, and default to .NET 10.
- `CHANGELOG.md`.
- Releases are published from `v<version>` tags through the Gitea API, with the changelog section as the notes and
  a `SHA256SUMS.txt`. The release adds a Linux arm64 archive.
- The Docs workflow builds the documentation site (`scripts/build-docs-site.sh`) with the build performance notes
  as a page and the XML API documentation, uploads it as an artifact, and can publish it to a pages branch.
- `scripts/Sync-Engine.ps1` (and `scripts/sync-engine.sh`) updates an engine's PlasmaBuild snapshot from a
  Plasma.Build commit, stops on engine changes it would overwrite unless `-Force`, keeps engine-owned files, records
  the commit in `UPSTREAM.json`, and can rebuild the prebuilt installer and Linux archive.
- `Directory.Build.props` imports an optional `Directory.Build.local.props` for checkout-specific settings.
- The docs site shows the version from `Directory.Build.props`, and tests fail when the Visual Studio extension, the
  installer build or a version written in the docs and samples disagrees with it.
- Draft changelog entries from commit prefixes with scripts/New-ChangelogDraft.ps1.
- `inspect --format json` reports the resolved build graph (schema version 2): each target's links with their kind,
  build order, compiled and imported modules, each workspace's build and IDE targets, each module's dependents and
  owners, and the rule files nothing uses. Version 1 fields are unchanged.

### Changed

- Intermediate files move to per-module folders shared between targets
  (`Intermediate/<folder>/Modules/<Module>-<hash>`), so the first build after updating rebuilds everything.
- Without `--keep-going`, a build stops starting new actions after the first failure.
- Compile, PCH, link and archive tools start directly instead of through a shell.
- Command builders are the only source of tool arguments: each configuration gets its flags, release builds define
  `NDEBUG` and link with `/OPT:REF /OPT:ICF`, and hidden symbol visibility is opt-in.
- Graph building shares one file snapshot across targets, caches header lookups and builds module graphs in
  parallel; rule discovery scans the project once and caches rule type maps.
- The global `--verbose`, `--quiet` and `--no-color` options take effect, and `--sdk-root` sets the SDK root.
- Short options keep one meaning across commands.
- `clean` honours its target and matches monolithic and architecture folders; `rebuild` cleans only the platform,
  configuration and architecture it builds, and takes `--monolithic`, `--no-unity`, `--sequential-targets` and the
  report options.
- The Visual Studio extension reads launch and deploy behaviour from launcher metadata.
- The Recommended .NET code analysis rules are build warnings.
- PlasmaBuild targets .NET 10 and C# 14.
- The product version is defined once, in `Directory.Build.props`; the CLI, the Visual Studio extension, the
  Windows installer and the Linux archive take it from there. `scripts/Build-WindowsInstaller.ps1` builds the
  installer locally.
- The Development configuration compiles optimised code; Debug remains the unoptimised configuration. Modules that
  must be stepped through in Development set `OptimizeCode`.
- Android native libraries are aligned for 16 KB memory pages, as Google Play requires.
- The Workbench is redesigned around the build. The top bar reads as the build it will run (target, platform,
  architecture, configuration and where it runs), a live timeline shows what ran on this PC, on agents and from the
  cache, and a failed build puts the first error with its file and line at the top. Problems are grouped by file,
  earlier builds are kept per project, and a command palette (`Ctrl+K`), a dark and a light theme and an editor
  command setting are new. Opening in an IDE, new projects and new rules move to side panels, and the Workbench now
  needs the Qt SVG module.
- The Workbench's Project screen draws the target dependency graph, resolves workspaces, targets and modules the way
  the CLI does (inferred and run-time target dependencies, modules owned by library targets), and reads the rules for
  the selected platform, architecture and configuration.
- The Workbench is rebuilt on PlasmaUI and no longer uses Qt. PlasmaBuild builds it from
  `src/PlasmaBuild.Workbench` (with PlasmaUI as a git submodule), so the installer and the Windows ZIP no longer carry
  the Qt runtime and are much smaller. It has every screen the Qt Workbench had, reads the build from the CLI's
  events, `--result-json` and the resolved `inspect` graph, and runs every CLI call in the background. Settings from
  the Qt Workbench are imported once. The Workbench runs on Windows only. Building a project's own Qt modules
  (`UseQt`, moc, uic, rcc and QtMsBuild projects) is unchanged.

### Fixed

- Builds stop on a mistyped configuration and list the valid values instead of building Development.
- A pre-build step that runs again only recompiles the actions that consume its outputs.
- Cancelling a build kills running tool process trees and no longer reports success.
- Response files use the host's quoting rules, and shell actions receive their command line unchanged.
- Clang and GCC honour the module warning level; GCC uses its precompiled header; Linux and FreeBSD honour `CXX`,
  `CC` and `AR` and archive GCC objects with `gcc-ar`.
- The hybrid executor honours `ContinueOnError`.
- The local action cache and content store write atomically and evict the least recently used blobs.
- Project generation no longer rewrites a build's response files, so the next build does not relink.
- Visual Studio and CMake projects use the build's include paths, definitions, optimisation and output folders;
  CMake evaluates rules per configuration; CMake, Rider and VS Code projects describe the host platform.
- Xcode index targets take settings from every source of a module, and the Profile scheme launches the right binary.
- Staged files are fingerprinted by size and time stamp instead of being read on every build.
- The local action cache no longer stands in for actions that produce files, so a cache hit cannot leave a missing
  or stale object file after the intermediates are cleaned.
- Shell hooks without outputs run on every build instead of being skipped as cached.
- The Workbench finds a development CLI under any target framework folder.
- The Workbench no longer freezes while it calls the CLI, Stop ends the compilers a build started, and falling back
  to another CLI no longer overwrites the CLI path saved in Settings.
- The PR and CodeQL workflows build the cross-platform solution filter.
- CI no longer fails on Gitea for want of GitHub-only actions: Codecov upload is optional and releases no longer
  depend on a GitHub release action.
- Linux and FreeBSD release builds remove unreferenced code with `--gc-sections`.

## [0.1.0-preview.30] - 2026-10-26

### Added

- CMake project generation, also used by Rider for indexing while builds run through PlasmaBuild.
- Platform plugins: a platform registry, plugin manifests and loader, platform folders and platform-specific
  source selection.
- Clang/GCC and MSVC command builders shared by the toolchains and the generators, with response-file quoting,
  and a Clang toolchain base for cross-compiling platform plugins.
- Optional studio-managed SDK root (`PLASMABUILD_SDK_ROOT`).
- `create`, `inspect` and `platforms` commands.
- Coordinator content-addressable storage, an embedded local build agent and a dashboard client.
- Target scheduler for building several targets concurrently.
- Compiler dependency files for header tracking, and build input snapshots.
- Linux installer and archive (`installer/linux/install.sh`, `scripts/package-linux.sh`), and Workbench packaging
  for the Windows installer.

### Changed

- Large rework of the build command, the action graph builder, the rule compiler and the Workbench.
- Unity builds and the parallel and hybrid executors track their inputs more precisely.

## [0.1.0-preview.23] - 2026-07-18

### Added

- Visual Studio extension with build-before-run, target selection, deployment and debugging integration.
- Per-user Windows installer with the CLI, the Workbench and the Visual Studio extension.
- Compilation database generation (`generate compile-commands`).
- Documentation site (`docs/`) and branding assets.
- Cross-platform solution filter (`PlasmaBuild.CrossPlatform.slnf`).

## Unversioned history

- 2026-06: the current `src/` layout: C# module, target and workspace rules, the action graph, local, parallel
  and hybrid execution, MSVC, Clang, Android NDK and Apple toolchains, IDE project generation, the distributed
  build foundation and the coordinator dashboard; then fixes and improvements from engine integration.
- 2025-10 to 2025-11: the first PlasmaBuild prototype, the Qt Workbench and packaging.

[Unreleased]: https://github.com/PlasmaEngine/PlasmaBuild/compare/v1.0.0...main
[1.0.0]: https://github.com/PlasmaEngine/PlasmaBuild/releases/tag/v1.0.0
