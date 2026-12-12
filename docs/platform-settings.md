# Platform and packaging settings

Use these properties in a [target](targets.md) constructor. Check the [platform requirements](platforms.md#what-each-platform-needs) first. Apply platform-specific choices inside [ConfigureForPlatform](build-context.md#apply-settings-conditionally).

## Windows and macOS

### WindowsSettings

| Property | Meaning |
|---|---|
| `Subsystem` | Select Auto, Console or Windows for the Windows subsystem. |
| `StaticRuntimeLibrary` | Link the static C runtime when enabled. |

### MacSettings

| Property | Meaning |
|---|---|
| `UniversalBinary` | Build a universal binary for arm64 and x86_64. |
| `AppBundle` | Package the executable as an application bundle. |
| `BundleIdentifier` | Supply the bundle identifier. |
| `BundleVersion` | Set the bundle version. |
| `InfoPlist` | Provide a custom property list for the bundle. |
| `InfoPlistEntries` | Add individual property list entries. |
| `BundleResources` | Include resource files in the bundle. |
| `BundleFrameworks` | Include frameworks in the bundle. |

## Packaging and Android

See the [Android walkthrough](platforms.md#android-experimental) for an example. Keep signing credentials outside source control and use the [signing environment variables](devices.md#android).

### PackagingSettings

| Property | Meaning |
|---|---|
| `Enabled` | Enable or disable packaging explicitly. |
| `DataDirectories` | List directories containing package data. |
| `RuntimeFiles` | Include runtime files in the package. |
| `ApplicationId` | Set the application identifier. |
| `DisplayName` | Set the name users see. |
| `Version` | Supply the displayed version string. |
| `VersionCode` | Set the numeric version code. |
| `OutputDirectory` | Override the package destination. |
| `Get<T>()` | Access typed platform settings. Calling `Packaging.Get<PlasmaBuild.Platforms.Android.AndroidPackageSettings>()` opts into Android packaging unless explicitly disabled. |

### AndroidPackageSettings

| Property | Meaning |
|---|---|
| `Format` | Choose the Android package format. |
| `ManifestTemplate` | Provide a custom Android manifest template. |
| `ResourceDirectory` | Specify the directory containing Android resources. |
| `ActivityName` | Set the activity class name. |
| `Orientation` | Set the requested screen orientation. |
| `MinSdkVersion` | Specify the minimum SDK level for the package. |
| `TargetSdkVersion` | Set the SDK level the application targets. |
| `Debuggable` | Control whether the package allows debugging. |
| `NativeLibraryName` | Name the native library loaded by the activity. |
| `IncludeOutputDirectoryLibraries` | Include additional native libraries from the output directory. |
| `StripLibraries` | Strip symbols from packaged libraries. |
| `TemplateValues` | Provide substitutions for the manifest template. |
| `BundletoolPath` | Point to the bundletool JAR for App Bundles. |
| `KeystorePath` | Locate the signing keystore. |
| `KeyAlias` | Select a signing key in the keystore. |
| `KeystorePassword` | Unlock the keystore. |
| `KeyPassword` | Unlock the selected signing key. |

## WebAssembly

See [WebAssembly target settings](webassembly.md#settings) for each option and its default. Modules can also [contribute JavaScript and exported functions](webassembly.md#modulewebassemblysettings).
