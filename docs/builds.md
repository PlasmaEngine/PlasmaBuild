# How builds run

What PlasmaBuild does between reading your rules and writing a binary, and the settings that change it.

## The action graph

Every build compiles your rules, resolves the modules and targets they describe, and creates a graph of actions: one for each precompiled header, compile, link, archive, copy and build step. PlasmaBuild then runs only the actions that are out of date.

The summary line at the end of a build counts the actions that executed, were skipped as up to date, and were restored from the cache. Creating the graph on every build is expected and fast; it does not mean anything was compiled.

## Incremental builds

An action runs again when something it depends on has changed:

- a source file;
- a header it includes, directly or through other headers, tracked from the compiler's own dependency files;
- a rule file, or a setting the rules produce, such as a definition or include path;
- its command line, held in a response file.

A header change is detected even when its time stamp is preserved. Generated source and response files are rewritten only when their contents change, so generating them does not cause a rebuild.

To see why PlasmaBuild would run an action, ask it. See [Understand a build](#understand-a-build).

## Configurations

| Configuration | What it builds |
| --- | --- |
| Debug | Unoptimised code with full debug information. |
| Development | Optimised code that can still be debugged. This is the default. Set `OptimizeCode` on a module you need to step through. |
| Release | Optimised code that defines `NDEBUG` and removes unreferenced code at link time. |
| Shipping | The most optimised build, for the version you give to users. |

Pick one with `--configuration`, or `-c`. A mistyped name stops the build and lists the valid ones.

## Precompiled headers

A module names the header to precompile with `PrecompiledHeaderFile`, or falls back to `SharedPCHHeaderFile`. Each module gets its own compiled PCH, built with the same definitions, language standard and compiler flags as the files that use it.

- C files compile without the C++ PCH.
- Editing any header the PCH includes rebuilds the PCH and the files that use it.
- With MSVC, debug information is stored in each object file (`/Z7`), so parallel compiles do not wait on a shared PDB.

Turn PCH off for a target with `UsePCHFiles = false`, or for a module with `PCHUsage.None` or `PCHUsage.NoPCHs`.

## Unity builds

A unity build compiles several source files as one, which saves the compiler from parsing the same headers again for each file. PlasmaBuild creates the batches for you.

- A batch holds at most 16 files or 256 KiB of source.
- C and C++ files go in separate batches.
- Batches stay the same when a file leaves one, so removing a file does not reshuffle the rest.
- Third-party modules compile file by file unless they set `UseUnityBuild = true`.

### Files you are editing

With adaptive unity, files that Git reports as modified, staged or untracked compile on their own. Editing one file then recompiles that file, not its whole batch. A fresh checkout in CI has no such files, so it gets full batches. Without Git, unity builds still work.

### When files clash

Two files in one batch can define the same file-local name. Find these before they break a build:

```sh
plasmabuild unity check MyGame
plasmabuild unity check MyGame --module Renderer --module Core
```

Then either rename one of them or keep a file out of batches with `UnityBuildExclusions`:

```csharp
UnityBuildExclusions.Add("Private/Win32Window.cpp");
```

To build without unity once, for diagnosis or comparison, pass `--no-unity`.

## Parallel builds

Actions run in parallel up to the job count, which you set with `--jobs`. Targets that do not depend on each other build at the same time and share that one limit: `--jobs 2` never runs more than two actions, however many targets are building.

PlasmaBuild remembers how long actions took in earlier builds and starts the longest chain first.

- Targets that would write the same binary or the same step output are built one after the other.
- `--sequential-targets` builds one target at a time and still compiles in parallel.
- After a failure, no new actions start. `--keep-going` builds everything that does not depend on the failure, then reports every failure together.

## Where files go

| Folder | Contents |
| --- | --- |
| `Binaries/<folder>` | Executables, libraries and the runtime files staged next to them. |
| `Intermediate/<folder>/Modules/<module>-<hash>` | A module's objects, PCH, unity files and response files. |
| `Intermediate/<folder>/Targets/<target>` | Link and build-step state for a target. |

`<folder>` is `<Platform>_<Configuration>` for a platform's default architecture and `<Platform>_<Architecture>_<Configuration>` for any other, such as `Windows_ARM64_Development`. Builds for different architectures never overwrite each other.

The hash in a module's folder covers its compile settings. Targets that compile a module with the same settings share its objects, so building a second target does not recompile it. When settings differ, each target keeps its own copy and the build warns with `PB5201`, listing the settings that differ.

## The build cache

The cache stores the outputs of compile, PCH, link and archive actions, keyed by everything that went into them. When the same action comes up again, after a clean or on another branch, its outputs are restored without running the tool.

```sh
plasmabuild cache stats     # location, size and hit rate
plasmabuild cache clear     # optional, deletes cached results and outputs
plasmabuild build MyGame --no-cache
```

The cache is per user. Move it with the `PLASMABUILD_CACHE_DIR` environment variable.

### Sharing a cache

A team or a CI system can share one cache over HTTP. It speaks the Bazel remote cache protocol.

```sh
# In a separate terminal for a local test
plasmabuild cache serve --bind 127.0.0.1 --port 8080 --max-size 200G

# In the project folder in another terminal on this machine
plasmabuild build MyGame --remote-cache http://127.0.0.1:8080
```

Clients send the token in `PLASMABUILD_CACHE_TOKEN`. Add `--remote-cache-read-only` on machines that should restore from the shared cache but never upload to it.

**Protect a shared cache.** Without a token anyone who can reach it can read and write outputs. See [cache setup](cache.md) before changing the binding. To rule out cached results, use `rebuild MyGame --no-cache`.

## Monolithic builds

`--monolithic` builds a target as one binary that compiles the modules of its library dependencies, instead of linking against them as separate libraries. Its output goes in a folder ending in `_Monolithic`, so it sits beside the normal build.

## Understand a build

| To find out | Use |
| --- | --- |
| Which actions would run, and why | `plasmabuild explain MyGame`, or `--dry-run` on a build. |
| What a file takes part in | `plasmabuild explain MyGame --file Source/Core/Private/Log.cpp` |
| Where the time went | `--trace build.json`, then open the file in `chrome://tracing` or Perfetto. |
| The result, from a script | `--result-json result.json` writes success, per-target status, outputs, counts, durations and parsed errors. |
| The exact command lines | `--verbose` prints the command line of every action that runs. |

## Measurements

These two comparisons measured a clean compile of one module of a game engine, with 98 C++ source files. They used MSVC 14.44.35207, the Development configuration and two compiler workers, on 2026-10-22. Each run used a fresh output directory, and each figure is the average of two runs.

| Comparison | Without | With | Change |
| --- | --- | --- | --- |
| Precompiled headers | 46.77 s | 24.17 s | 48.3% less time, about 1.94 times the throughput. Includes generating the PCH. |
| Unity builds, PCH on in both | 24.31 s | 6.86 s | About 72% less time. Compile and PCH actions fell from 99 to 10. |

The times cover graph construction and compilation. They leave out rule loading, other modules, linking and packaging, so they do not predict the length of a whole build.

See [native build performance](build-performance.md) for validation steps and cache measurements.
