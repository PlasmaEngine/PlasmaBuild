# Build context

PlasmaBuild passes a `BuildContext` to each rule constructor. Pass it to `base(context)` and read the protected `Context` property in helper methods. The same rule can choose different source files, libraries or settings for each build.

## Apply settings conditionally

Place this example inside a module constructor. The library and definition settings are public, so they also reach consumers.

```csharp
ConfigureForPlatform(TargetPlatform.Windows, () =>
{
    PublicDefinitions.Add("PLATFORM_WINDOWS=1");
    PublicSystemLibraries.Add("user32.lib");
});

ConfigureForPlatform(TargetPlatform.Linux, () =>
{
    PublicDefinitions.Add("PLATFORM_LINUX=1");
    PublicSystemLibraries.Add("pthread");
});

ConfigureForConfiguration(BuildConfiguration.Shipping, () =>
{
    OptimizeCode = OptimizationLevel.Shipping;
});
```

Run `plasmabuild inspect --platform Windows --arch X64 --configuration Shipping` from the project directory to check the selected context.

## BuildContext members

### Build inputs

| Property | Meaning |
|---|---|
| `Platform` | Selected target platform. |
| `Architecture` | Selected CPU or WebAssembly architecture. |
| `Configuration` | Requested build configuration. |
| `GetContextId()` | Return the platform, architecture and configuration as one identifier for logs. |
| `ProjectRoot` | Base directory for project-relative paths. |
| `OutputDirectory` | Directory for final outputs. |
| `IntermediateDirectory` | Directory for generated and intermediate files. |
| `GlobalDefinitions` | Preprocessor definitions for the build. |
| `ParallelJobs` | Number of jobs available for parallel execution. |
| `UseUnityBuild` | Whether source batching is enabled. |
| `UsePCH` | Whether precompiled headers are allowed. |
| `UseIncrementalLinking` | Whether incremental linking is requested. |
| `UseDistributedBuild` | Whether the build requests distributed execution. |
| `CoordinatorAddress` | Endpoint for the coordinator. |
| `LinkType` | Selected link mode. |
| `CodeGeneration` | Instrumentation and linking choices in `CodeGenerationSettings`. |
| `Toolchain` | Resolved `ToolchainInfo` for this context. May be null. |
| `ToolchainResolver` | Resolver supplied by the host for this context. |
| `DefaultToolchainResolver` | Default resolver supplied by the host. |

### ToolchainInfo

| Property | Meaning |
|---|---|
| `Name` | Toolchain identifier. |
| `Version` | Toolchain version. |
| `CompilerPath` | Path to the compiler. |
| `LinkerPath` | Path to the linker. |
| `ArchiverPath` | Path to the archive tool. |
| `AssemblerPath` | Path to the assembler. |
| `SysrootPath` | Root directory for target system files. |
| `SdkRoot` | Root of the selected SDK. |
| `SdkVersion` | Selected SDK version. |
| `SdkPaths` | Additional SDK paths. |
| `Environment` | Environment variables for the toolchain. |

## Platform extensions

Modules and targets can call `ConfigureForPlatform`, `ConfigureForPlatformGroup`, `IsPlatformInGroup` and `ConfigureForConfiguration`. To extend a rule from a separate file, apply `[PlatformExtension("Windows")]` to a `ModuleExtension<HelloModule>` or `TargetExtension<HelloTarget>` subclass and override `Apply`. Place platform-specific sources under `Platforms/Windows/` or the relevant platform or group.

For platform-specific output settings, see [platform and packaging settings](platform-settings.md).
