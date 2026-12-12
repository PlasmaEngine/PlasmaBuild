# Rule API reference

Start with `plasmabuild create project Hello` and edit the generated constructors. Rules are executable C# code. Review unfamiliar rules and plugins before running even `inspect`. Import `PlasmaBuild.Core.Configuration` and `PlasmaBuild.Core.Rules` and pass the constructor's `BuildContext context` to `base(context)`.

## Discovery and context

Use `Hello.module.cs`, `Hello.target.cs` and `Hello.workspace.cs` with classes `HelloModule`, `HelloTarget` and `HelloWorkspace`. Reference classes by name in lists. The protected `Context` is available throughout each rule. `TargetRules.Platform` reads the context platform. The loader supplies `Name` and `RuleFilePath`. Put shared helpers in `*.pb.cs`. In a workspace, derive from `WorkspaceRules` and add each target with `TargetNames.Add("HelloTarget")`. Build the target and use the workspace for IDE generation.

The nearest `plasmabuild.json` in the rules directory or its parents can require a version, for example `{ "minimumVersion": "1.0.0" }`. The loader checks this before compiling rules. A `.plasmabuildignore` applies below its folder. Use `Vendor/` to skip directories, `/Scratch/` to anchor one, `**` across directories and `!` to re-include a path. Later and deeper patterns win. Re-include the parent first because skipped folders are never entered. Discovery skips `Intermediate`, `Binaries`, `.git`, `.vs`, `.vscode`, `.idea`, `.plasmabuild` and `node_modules` by default. Top-level `Output` is reserved for staging.

| BuildContext members | Use |
|---|---|
| `Platform`, `Architecture`, `Configuration`, `GetContextId()` | Branch on the requested build and identify it in logs. |
| `ProjectRoot`, `OutputDirectory`, `IntermediateDirectory` | Resolve source, final and generated paths. |
| `GlobalDefinitions`, `ParallelJobs`, `UseUnityBuild`, `UsePCH`, `UseIncrementalLinking`, `UseDistributedBuild`, `CoordinatorAddress`, `LinkType`, `CodeGeneration` | Read build-wide options. `CodeGenerationSettings` carries instrumentation and link choices. Configure your own target or module in its constructor. |
| `Toolchain` | May be null. `ToolchainInfo` exposes `Name`, `Version`, `CompilerPath`, `LinkerPath`, `ArchiverPath`, `AssemblerPath`, `SysrootPath`, `SdkRoot`, `SdkVersion`, `SdkPaths` and `Environment`. Hosts supply `ToolchainResolver` or `DefaultToolchainResolver`. |

Modules and targets can call `ConfigureForPlatform`, `ConfigureForPlatformGroup`, `IsPlatformInGroup` and `ConfigureForConfiguration`. To extend a rule from a separate file, apply `[PlatformExtension("Windows")]` to a `ModuleExtension<HelloModule>` or `TargetExtension<HelloTarget>` subclass and override `Apply`. Place platform-specific sources under `Platforms/Windows/` or the relevant platform or group.

## ModuleRules

```csharp
public class HelloModule : ModuleRules
{
    public HelloModule(BuildContext context) : base(context)
    {
        SourceDirectory = "Source/Hello";
        PublicIncludePaths.Add("Public");
        PrivateIncludePaths.Add("Private");
        ConfigureForConfiguration(BuildConfiguration.Debug,
            () => OptimizeCode = OptimizationLevel.Disabled);
    }
}
```

| Property | Meaning |
|---|---|
| `Type`, `Language` | `ModuleType` is Runtime (default), Editor, ThirdParty, Plugin or Test. `ModuleLanguage` is Cpp or CSharp. |
| `Enabled`, `DisabledReason` | Exclude this module for a context and explain why. Targets have the same pair. |
| `SourceDirectory`, `AdditionalSourceDirectories` | Project-relative module root and extra source roots. |
| `PublicDependencies`, `PrivateDependencies` | Use `PublicDependencies.Add("CoreModule")` if the module's headers expose Core. Use private dependencies for implementation details. |
| `PublicIncludePaths`, `PrivateIncludePaths`, `IncludePaths` | Add module-relative folders. The last property reads the combined list. |
| `PublicDefinitions`, `PrivateDefinitions`, `ForcedIncludes` | Add definitions such as `USE_LOG=1` and headers to include in every translation unit. |
| `PublicLibraries`, `PrivateLibraries`, `PublicSystemLibraries`, `PublicFrameworks` | Link libraries, system names and Apple frameworks. Public settings propagate to consumers. |
| `GeneratedOutputType`, `ExportsSymbols` | Select Default, StaticLibrary or SharedLibrary for generated projects and indicate symbol export. |
| `CppStandard`, `CStandard` | Cpp14, Cpp17, Cpp20, Cpp23 or Latest. C uses C11, C17 (default), C23 or Latest. |
| `WarningLevel`, `TreatWarningsAsErrors` | Off, Level1 through Level4 or EnableAll. These two and `CppStandard` inherit target defaults unless explicitly set. `IsWarningLevelSet`, `IsTreatWarningsAsErrorsSet` and `IsCppStandardSet` identify overrides. `ModuleLanguageSettings.Resolve(module, target)` returns the effective values. |
| `EnableExceptions`, `EnableRTTI`, `OptimizeCode` | Exceptions and RTTI start enabled. Override optimization with Disabled, Debug, Development, Shipping, Size or SizeAndSpeed. |
| `PCHUsage`, `PrecompiledHeaderFile`, `SharedPCHHeaderFile` | UseExplicitOrShared or UseSharedPCHs permits a PCH. Supply a real header path. The explicit path wins. None or NoPCHs disables it. |
| `UseUnityBuild`, `UnityBuildExclusions` | Inherit the target setting or override per module. List sources that need individual compilation. |
| `AdditionalCompilerFlags`, `AdditionalLinkerFlags` | Append tool-specific arguments. Guard them by platform. |
| `AssemblySources`, `CollectAssemblySources`, `AdditionalAssemblerFlags`, `HasAssemblySources` | List module-relative assembly files or opt into discovery. Use `.asm` on Windows and `.s` or preprocessed `.S` with Unix drivers. Supply assembler defines separately. The last property reports whether assembly was requested. |
| `RuntimeDependencies` | Add module names or stage files as described below. |
| `WebAssemblySettings` | `ModuleWebAssemblySettings` contributes `JsLibraries`, `PreJs`, `PostJs` and `ExportedFunctions` to the final link. `IsEmpty` checks these lists. |

For generated Visual Studio projects, `IsCSharpProject` follows `Language`. Set `CSharpVersion` (CSharp10 through CSharp14 or Latest), `TargetFramework` (Net60 through Net90, Net100, NetStandard20 or NetStandard21), `PackageReferences` (`Name/Version`), `AssemblyReferences`, `EnableNullable` and `ImplicitUsings`. Supply your own C# sources. For Qt integration use `UseQt(QtVersion.Qt6, "Core", "Widgets")`, `QtVersion` (None, Qt5, Qt6), `QtModules`, `QtPath`, `EnableMoc`, `EnableUic` and `EnableRcc`. `IsQtProject` follows the Qt version. These settings describe generated projects. The Windows Workbench itself uses PlasmaUI.

## TargetRules

```csharp
public class HelloTarget : TargetRules
{
    public HelloTarget(BuildContext context) : base(context)
    {
        Type = TargetType.Executable;
        ExtraModules.Add("HelloModule");
        ConfigureForConfiguration(BuildConfiguration.Shipping,
            () => EnableLTO = true);
    }
}
```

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

## Runtime files and steps

On a module or target, `RuntimeDependencies.Add("AudioModule")` names a module. To stage existing inputs beside the output, use `AddFile("Data/config.json", "config.json")`, `AddDirectory("Data", "Data")` or `AddGlob("Data/*.txt", "Data")` on the same list. Sources are absolute or project-relative. Destinations are output-relative. `Files` holds `RuntimeFile` records with `Kind` (File, Directory or Glob), `Source` and `Destination`.

A `BuildStep` requires `Description` and `Command`. Set `WorkingDirectory` and `Environment` as needed. Declare `Inputs` and `Outputs` for incremental execution. Steps without outputs always run. Leave `ContinueOnError` false to stop on failure. For in-process work, set `ManagedAction` to a callback taking a `BuildStepContext` (working directory and environment) and cancellation token. Return a task with `BuildStepResult.Succeeded()` or `BuildStepResult.Failed(message)`. Results expose `Success`, `ExitCode`, `StandardOutput` and `StandardError`.

## Platform settings

- `WindowsSettings` (`WindowsTargetSettings`) selects `Subsystem` (Auto, Console or Windows) and `StaticRuntimeLibrary`.
- `MacSettings` (`MacTargetSettings`) controls `UniversalBinary`, `AppBundle`, `BundleIdentifier`, `BundleVersion`, `InfoPlist`, `InfoPlistEntries`, `BundleResources` and `BundleFrameworks`.
- `PackagingSettings` provides `Enabled`, `DataDirectories`, `RuntimeFiles`, `ApplicationId`, `DisplayName`, `Version`, `VersionCode`, `OutputDirectory` and typed `Get<T>()` settings. For Android set `AndroidMinSdkVersion` on the target. Calling `Packaging.Get<PlasmaBuild.Platforms.Android.AndroidPackageSettings>()` opts in unless explicitly disabled. Set `Format`, `ManifestTemplate`, `ResourceDirectory`, `ActivityName`, `Orientation`, `MinSdkVersion`, `TargetSdkVersion`, `Debuggable`, `NativeLibraryName`, `IncludeOutputDirectoryLibraries`, `StripLibraries` and `TemplateValues` as needed. Use `BundletoolPath` for bundles. Supply `KeystorePath`, `KeyAlias`, `KeystorePassword` and `KeyPassword` through the signing environment instead of committing secrets.
- `WebAssemblySettings` (`WebAssemblyTargetSettings`) controls `Threads`, `ThreadPoolSize`, `MainOnWorker`, `ShippingLinkTimeOptimization`, `Simd`, `WebGpu`, `WebGL` (None or WebGL2), `Allocator` (Mimalloc, DlMalloc or EmMalloc), `AudioWorklet` and `Exceptions` (Wasm, JavaScript or Disabled).
- Set memory in bytes with `InitialMemory`, `AllowMemoryGrowth`, `MaximumMemory` and `StackSize`. Choose `Async` (None, Jspi or Asyncify). Add `WebAssemblyFile` entries with `Source` and optional `MountPath` to `PreloadFiles` or `EmbedFiles`. Control output with `HtmlShell`, `ShellFile`, `Modularize`, `ExportName`, `ExportedFunctions`, `ExportedRuntimeMethods` and `ExtraLinkerFlags`.
