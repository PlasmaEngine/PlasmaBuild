# Platform and packaging settings

Use these properties in a [target](targets.md) constructor. Check the [platform requirements](platforms.md#what-each-platform-needs) first. Apply platform-specific choices inside [ConfigureForPlatform](build-context.md#apply-settings-conditionally).

## Windows and macOS

- `WindowsSettings` (`WindowsTargetSettings`) selects `Subsystem` (Auto, Console or Windows) and `StaticRuntimeLibrary`.
- `MacSettings` (`MacTargetSettings`) controls `UniversalBinary`, `AppBundle`, `BundleIdentifier`, `BundleVersion`, `InfoPlist`, `InfoPlistEntries`, `BundleResources` and `BundleFrameworks`.

## Packaging and Android

See the [Android walkthrough](platforms.md#android-experimental) for an example.

`PackagingSettings` provides `Enabled`, `DataDirectories`, `RuntimeFiles`, `ApplicationId`, `DisplayName`, `Version`, `VersionCode`, `OutputDirectory` and typed `Get<T>()` settings. For Android set `AndroidMinSdkVersion` on the target. Calling `Packaging.Get<PlasmaBuild.Platforms.Android.AndroidPackageSettings>()` opts in unless explicitly disabled. Set `Format`, `ManifestTemplate`, `ResourceDirectory`, `ActivityName`, `Orientation`, `MinSdkVersion`, `TargetSdkVersion`, `Debuggable`, `NativeLibraryName`, `IncludeOutputDirectoryLibraries`, `StripLibraries` and `TemplateValues` as needed. Use `BundletoolPath` for bundles. Supply `KeystorePath`, `KeyAlias`, `KeystorePassword` and `KeyPassword` through the signing environment instead of committing secrets.

## WebAssembly

See [WebAssembly builds](webassembly.md) for setup, defaults and browser deployment.

- `WebAssemblySettings` (`WebAssemblyTargetSettings`) controls `Threads`, `ThreadPoolSize`, `MainOnWorker`, `ShippingLinkTimeOptimization`, `Simd`, `WebGpu`, `WebGL` (None or WebGL2), `Allocator` (Mimalloc, DlMalloc or EmMalloc), `AudioWorklet` and `Exceptions` (Wasm, JavaScript or Disabled).
- Set memory in bytes with `InitialMemory`, `AllowMemoryGrowth`, `MaximumMemory` and `StackSize`. Choose `Async` (None, Jspi or Asyncify). Add `WebAssemblyFile` entries with `Source` and optional `MountPath` to `PreloadFiles` or `EmbedFiles`. Control output with `HtmlShell`, `ShellFile`, `Modularize`, `ExportName`, `ExportedFunctions`, `ExportedRuntimeMethods` and `ExtraLinkerFlags`.
