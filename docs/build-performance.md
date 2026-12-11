# Native build performance

## Precompiled headers in direct builds

The direct `plasmabuild build` action graph now resolves a module's
`PrecompiledHeaderFile`, falling back to `SharedPCHHeaderFile`. Previously it
ignored `SharedPCHHeaderFile`, including the declarations used by most
PlasmaEngine modules.

PCH generation and consumption use the same optimization, definitions, language
standard, exception/RTTI settings, debug setting and additional compiler flags.
`BuildContext.UsePCH = false`, `TargetRules.UsePCHFiles = false`, and either
`PCHUsage.None` or `PCHUsage.NoPCHs` disable PCH use. C files compile separately
without the C++ PCH. Shared header declarations produce a PCH per module; they do
not share compiled PCH binaries across modules with different definitions.

For MSVC, the graph generates a dedicated translation unit, uses matching
`/Yc` and `/Yu` header names, force-includes that header, and links the PCH's
companion object. PCH compilations use `/Z7` when debug information is enabled,
so parallel consumers do not contend on a shared compiler PDB. Debug symbols
remain available in the linked output. Generated source and response files are
only rewritten when their contents change.

Compiler dependency files track transitive headers. A nested-header edit
invalidates the PCH and its consumers, including when its timestamp is preserved.
An unchanged second build skips the PCH, compilations and link.

## Unity builds in direct builds

`plasmabuild build` now generates bounded unity batches before creating compile
actions. It honors the context, target and module unity settings and
`ModuleRules.UnityBuildExclusions`. C and C++ batches remain separate, PCH source
files compile individually, and platform filtering happens before batching.
Declared pre-build source outputs can participate even on their first build.

By default a batch contains at most 16 files or 256 KiB of source. Generated
files have deterministic ordering and are written only when content changes.
Compiler dependency files track the original sources included by each batch,
so source edits and removals invalidate the appropriate compilation. An
unchanged rebuild skips compilation and linking.

Adaptive unity uses Git's modified, staged and untracked source set, captured
once per build invocation. These files compile separately. Fresh checkout
timestamps do not disable unity in CI. Without Git, ordinary unity still works.
Third-party modules default to individual compilation; set their
`UseUnityBuild = true` explicitly only when the vendor sources support unity.

PlasmaEngine rules exclude known conflicting files in Core, Foundation, Texture,
RendererCore, GameEngine, EditorEngineProcess and InspectorPlugin. EditorUi,
GuiFoundation, ProfilerUI, EditorFramework, EditorPluginAssets, EditorPluginScene
and Inspector retain individual compilation because their UI sources reuse many
file-local constants and helper names. These modules still benefit from PCH.

Use `plasmabuild build <target> --no-unity` to override all unity settings for
diagnosis or comparison.

## Parallel targets

Independent target graphs now run concurrently. Each target waits for its
resolved dependency closure, including optional/runtime targets and monolithic
host dependencies. Import libraries are discovered after those dependencies
finish. Failure stops new target scheduling and drains targets already running.

All target graphs share the executor's worker limits: `--jobs 2` still permits
only two local actions at once. Distributed execution likewise shares its local
and remote limits across targets. Parallel progress includes target names, and
action event IDs are unique across target graphs.

Direct builds place compiler intermediates under
`Intermediate/<folder>/Modules/<module>-<hash>`, where the hash covers the
module's full compile settings (include paths, definitions, optimization,
warnings, debug info, PCH and unity settings). Targets that compile a module
with the same settings share its objects, PCHs, unity files, response files and
dependency state, so building a second target does not recompile it. Targets
that compile a module differently keep separate copies, and the build warns
(PB5201) with the settings that differ. Link and build-step state stays under
`Intermediate/<folder>/Targets/<target>`.

`<folder>` is `<Platform>_<Configuration>` for a platform's default
architecture and `<Platform>_<Architecture>_<Configuration>` for any other
(for example `Windows_ARM64_Development`). `Binaries` uses the same folder
names, so x64 and ARM64 builds never overwrite each other.

Targets claiming the same final binary, declared build-step output or module
intermediate folder are serialized. Custom steps must declare the files they write so the scheduler can
coordinate shared outputs. `--sequential-targets` restores target-at-a-time
execution while retaining parallel compilation and the same intermediate layout.

## Validation

On 2026-10-22, a local clean-compilation comparison used PlasmaEngine's actual
`CoreModule` (98 C++ source files), MSVC 14.44.35207, Development configuration,
and two compiler workers. Each run used a separate empty output directory.
Run order was PCH disabled, enabled, enabled, disabled to check order effects.

- PCH disabled: 48.22 s and 45.33 s; average 46.77 s.
- PCH enabled: 24.06 s and 24.29 s; average 24.17 s, including PCH generation.
- The measured reduction was 48.3%, or approximately 1.94 times the throughput.

These wall times include graph construction and compilation, but exclude rule
loading, other engine modules, linking, packaging and uploading. They are not
AppVeyor measurements or a prediction of the complete CI job's duration.

A subsequent CoreModule comparison kept PCH enabled in both modes, used two
workers and fresh output directories, and ran individual/unity/unity/individual:

- Individual compilation: 25.56 s and 23.07 s; average 24.31 s.
- Unity compilation: 6.82 s and 6.91 s; average 6.86 s.
- Unity reduced elapsed compilation time by approximately 72% and reduced
  compile/PCH actions from 99 to 10 after applying source exclusions.

The Windows Development RendererCore dependency build also completed compilation
and linking for all eight targets (343 actions), with RendererVulkan and
RendererDX12 overlapping. This is a correctness check, not a controlled
scheduling benchmark. The complete editor CI job, packaging and upload remain
to be validated in CI.

Run the graph and compiler integration checks from the repository root:

```powershell
dotnet test tests/PlasmaBuild.Core.Tests/PlasmaBuild.Core.Tests.csproj
dotnet test tests/PlasmaBuild.CLI.Tests/PlasmaBuild.CLI.Tests.csproj
```

The MSVC integration test compiles and runs an executable with a mixed C/C++
module, checks an unchanged rebuild, then edits a transitive header without
changing its timestamp and verifies the new executable's result. It requires
Windows with the MSVC SDK and is explicitly skipped elsewhere. Clang command
generation is covered by graph tests; those tests do not execute Clang.

Unity integration coverage compiles and runs mixed C/C++ executables, verifies
two concurrent targets using the same module with different definitions, checks
generated sources on a first build, and checks incremental edits/removals.
Scheduler coverage checks dependency ordering, failure draining, shared outputs
and executor worker limits across concurrent graphs. The Core and CLI suites
passed 332 tests before further local testing was deferred to CI.

## CI rollout and further work

PlasmaEngine's AppVeyor job installs its checked-in
`Data/Tools/Precompiled/PlasmaBuild-Windows-x64-Setup.exe`. Source changes in this
repository only reach that job after publishing an updated PlasmaBuild package
and replacing the installer. A module benchmark does not establish that the
entire build, packaging and upload fit within the one-hour limit.

On 2026-10-22 the engine's bundled installer was replaced with
`0.1.0-preview.30`, built from the updated local sources with the PCH, unity and
parallel-target changes. Its existing filename is preserved, so AppVeyor and
`Setup.ps1` pick up the update without configuration changes. Packaging completed;
installer execution and further engine validation are left to CI.

Further opportunities found during this investigation:

- The engine AppVeyor configuration has no cache and caps workers at two.
  Cache selected SDK downloads first. Validate compiled-output restoration and
  cache invalidation before relying on a compiler cache; the local executor's
  action-cache hit path currently does not restore output files from storage.
- The engine job packages all selected binaries, source and data on every run.
  A separate packaging job or release-only packaging can preserve compile time
  within a fixed job deadline.

AppVeyor documents standard workers with two CPU cores and small memory budgets;
raising the job count alone is not a reliable substitute for a larger worker.
Its Free/Basic cache quota is 1 GB per account, so cache selection and transfer
cost matter. See [build environments](https://www.appveyor.com/docs/build-environment/)
and [build caching](https://www.appveyor.com/docs/build-cache/).
