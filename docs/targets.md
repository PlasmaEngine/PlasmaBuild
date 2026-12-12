# Targets

A target selects an output type, the modules to build, and the platforms that can build it. Run `plasmabuild build Hello` for `HelloTarget`. Use the full class name `HelloTarget` when listing it in a [workspace](workspaces.md).

## Build an executable

The [first project](README.md#create-a-project) creates `Hello.target.cs`. Its `ExtraModules` list contains `HelloModule`. Keep an entry point such as `main` in the program. `LaunchModuleName` alone cannot supply it.

## Create a static library

After adding [the Greeting module](modules.md), run these commands once from the Hello directory on Windows.

```sh
plasmabuild create target Greetings --type StaticLibrary --module Greeting
plasmabuild build Greetings
```

Check `Binaries/Windows_Development/Greetings.lib` on Windows x64. The CLI converts `--module Greeting` to `GreetingModule` in `Greetings.target.cs`.

```csharp
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class GreetingsTarget : TargetRules
{
    public GreetingsTarget(BuildContext context) : base(context)
    {
        Type = TargetType.StaticLibrary;
        SupportedPlatforms.Clear();
        SupportedPlatforms.Add(TargetPlatform.Windows);

        UsePCHFiles = true;
        UseUnityBuild = true;

        ExtraModules.Add("GreetingModule");
    }
}
```

## Build dependencies in order

Run `plasmabuild build Hello` again. The private dependency on `GreetingModule` lets PlasmaBuild infer that the `Greetings` library must be built first. With `InferTargetDependencies` disabled, list required targets explicitly. Use `OptionalTargetDependencies` only if the build can succeed without that target.

To build on another platform, add it to `SupportedPlatforms` in **both** targets and check the [toolchain requirements](platforms.md). To see the planned actions, use `plasmabuild build Hello --dry-run`. To open both targets together, [create a workspace](workspaces.md).

## TargetRules

### Output and platforms

| Property | Meaning |
|---|---|
| `Type` | Select Executable (default), StaticLibrary, SharedLibrary or HeaderOnly. |
| `SupportedPlatforms` | List the platforms this target can build for. Clear the defaults before adding an explicit allowlist. |
| `Name` | Target name derived from the class name. |
| `RuleFilePath` | Path to the file that declared this target, supplied by the loader. |
| `Platform` | Target platform from the [build context](build-context.md). |
| `Enabled` | Set to false to exclude this target in the current context. |
| `DisabledReason` | Explain why the target is unavailable. |
| `OutputName` | Override the binary name. |
| `OutputDirectory` | Override the folder for the final output. |
| `UsePlatformDefaults` | Apply defaults registered by the selected platform. |
| `WindowsSettings` | Configure the Windows subsystem and C runtime. |
| `MacSettings` | Configure macOS bundles and universal binaries. |
| `WebAssemblySettings` | Configure browser output and Emscripten options. |
| `AndroidMinSdkVersion` | Set the minimum Android SDK level for this target. |
| `Packaging` | Configure package contents and metadata. |

### Modules and dependencies

| Property | Meaning |
|---|---|
| `ExtraModules` | List module class names to compile into this target. |
| `LaunchModuleName` | Identify the module containing the program entry point. |
| `TargetDependencies` | List targets that must build first. |
| `OptionalTargetDependencies` | Build these targets first when present and enabled. |
| `RuntimeTargets` | Include child programs in generated workspaces. |
| `RuntimeDependencies` | Declare [files to stage](runtime-files.md) or modules needed at runtime. |
| `InferTargetDependencies` | Allow module references to add library targets automatically. Enabled by default. |
| `InferredTargetDependencies` | Inspect the library dependencies discovered from module references. |
| `LinkType` | Choose Default, Monolithic or Modular. Default follows the context for executables. |
| `IsMonolithic` | Check whether the target links its library modules into a single binary. |
| `HostExecutable` | Name the monolithic host from which a library imports symbols. |

### Compiler and linker settings

| Property | Meaning |
|---|---|
| `GlobalDefinitions` | Apply preprocessor definitions to every module in this target. |
| `DefaultCppStandard` | Set the C++ standard inherited by modules. Defaults to Cpp20. |
| `DefaultWarningLevel` | Set the inherited warning level. Defaults to Level4. |
| `DefaultTreatWarningsAsErrors` | Treat warnings as errors unless a module overrides this. Defaults to false. |
| `UseUnityBuild` | Combine source files into batches. Enabled by default. |
| `UseAdaptiveUnityBuild` | Keep files changed in Git out of unity batches. Enabled by default. |
| `UsePCHFiles` | Allow precompiled headers. Enabled by default. |
| `UseIncrementalLinking` | Request incremental linking where supported. Release and Shipping link without it. |
| `GenerateDebugInfo` | Request debug symbols. Enabled by default. |
| `EnableLTO` | Enable link-time optimization. |
| `HideSymbolsByDefault` | Request hidden symbol visibility on supported platforms. |
| `WriteSoname` | Write a shared library SONAME on Linux, FreeBSD or Android. |
| `Sanitizers` | Select supported Address, Undefined or Thread instrumentation. See PB1011 for incompatible settings. |
| `EnableCoverage` | Request coverage instrumentation from a supported compiler. |
| `ProfileGuidedOptimization` | Choose None, Generate or Use. |
| `ProfileGuidedOptimizationProfile` | Set the path to the profiling data. |
| `GetCodeGenerationSettings()` | Collect the effective code generation options. |

### Execution

| Property | Meaning |
|---|---|
| `MaxParallelActions` | Limit concurrent actions for this target. |
| `EnableDistributedBuild` | Opt into the experimental local coordinator by default. |
| `PreBuildSteps` | Run ordered commands before building the target. |
| `PostBuildSteps` | Run ordered commands after building the target. |

### InferredTargetDependency

| Property | Meaning |
|---|---|
| `TargetName` | Name of the library target added to the build. |
| `DependentModule` | Module that needs the dependency. |
| `Module` | Module provided by the library. |
| `Reason` | Explanation of how PlasmaBuild inferred this dependency. |

For worked examples, see [build steps](build-steps.md), [runtime files](runtime-files.md) and [platform and packaging settings](platform-settings.md).
