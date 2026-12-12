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

| BuildContext members | Use |
|---|---|
| `Platform`, `Architecture`, `Configuration`, `GetContextId()` | Branch on the requested build and identify it in logs. |
| `ProjectRoot`, `OutputDirectory`, `IntermediateDirectory` | Resolve source, final and generated paths. |
| `GlobalDefinitions`, `ParallelJobs`, `UseUnityBuild`, `UsePCH`, `UseIncrementalLinking`, `UseDistributedBuild`, `CoordinatorAddress`, `LinkType`, `CodeGeneration` | Read build-wide options. `CodeGenerationSettings` carries instrumentation and link choices. Configure your own target or module in its constructor. |
| `Toolchain` | May be null. `ToolchainInfo` exposes `Name`, `Version`, `CompilerPath`, `LinkerPath`, `ArchiverPath`, `AssemblerPath`, `SysrootPath`, `SdkRoot`, `SdkVersion`, `SdkPaths` and `Environment`. Hosts supply `ToolchainResolver` or `DefaultToolchainResolver`. |

## Platform extensions

Modules and targets can call `ConfigureForPlatform`, `ConfigureForPlatformGroup`, `IsPlatformInGroup` and `ConfigureForConfiguration`. To extend a rule from a separate file, apply `[PlatformExtension("Windows")]` to a `ModuleExtension<HelloModule>` or `TargetExtension<HelloTarget>` subclass and override `Apply`. Place platform-specific sources under `Platforms/Windows/` or the relevant platform or group.

For platform-specific output settings, see [platform and packaging settings](platform-settings.md).
