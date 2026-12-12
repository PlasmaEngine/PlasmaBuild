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

`Name` comes from the class. The loader sets `RuleFilePath`. `Platform` reads the [build context](build-context.md). Use `Enabled` and `DisabledReason` to exclude a target for a particular context and explain why.

| Property | Meaning |
|---|---|
| `Type`, `SupportedPlatforms` | Executable, StaticLibrary, SharedLibrary or HeaderOnly. Clear the default list before adding an explicit allowlist. |
| `ExtraModules`, `LaunchModuleName` | Include modules and identify the entry module. The executable still needs an entry point. |
| `TargetDependencies`, `OptionalTargetDependencies`, `RuntimeTargets` | Build required dependencies first, include available optional dependencies and name runtime children such as helper programs. |
| `InferTargetDependencies`, `InferredTargetDependencies` | By default, module references can add library targets. Inspect each `InferredTargetDependency` via `TargetName`, `DependentModule`, `Module` and `Reason`. Turn inference off to list dependencies manually. |
| `LinkType`, `IsMonolithic`, `HostExecutable` | Default follows context for executables. Monolithic folds library modules into the binary. Modular keeps separate links. A library can name its monolithic host for symbol imports. |
| `OutputName`, `OutputDirectory`, `RuntimeDependencies` | Override the artifact name or directory and declare runtime files or modules. |
| `GlobalDefinitions`, `DefaultCppStandard`, `DefaultWarningLevel`, `DefaultTreatWarningsAsErrors` | Set target-wide defines and module defaults (Cpp20, Level4, false). |
| `UseUnityBuild`, `UseAdaptiveUnityBuild`, `UsePCHFiles`, `UseIncrementalLinking` | Enabled by default. Adaptive unity keeps Git changes out of batches. Toolchain support varies. |
| `MaxParallelActions`, `EnableDistributedBuild` | Cap jobs or opt into the local coordinator by default. |
| `GenerateDebugInfo`, `EnableLTO`, `HideSymbolsByDefault`, `WriteSoname` | Request debug info, link optimization, hidden visibility or a shared library SONAME (Linux, FreeBSD and Android). |
| `Sanitizers`, `EnableCoverage` | Combine supported Address, Undefined or Thread flags, or enable coverage. Check PB1011 for incompatible settings. |
| `ProfileGuidedOptimization`, `ProfileGuidedOptimizationProfile` | Choose None, Generate or Use and set a profile path. `GetCodeGenerationSettings()` collects target code generation choices. |
| `UsePlatformDefaults`, `Packaging` | Apply registered platform defaults and configure packaging. |
| `PreBuildSteps`, `PostBuildSteps` | Add ordered custom work around the build. |


For worked examples, see [build steps](build-steps.md), [runtime files](runtime-files.md) and [platform and packaging settings](platform-settings.md).
