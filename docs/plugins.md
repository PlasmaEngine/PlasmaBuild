# Platform plugins

A platform plugin adds a target platform to PlasmaBuild without changing PlasmaBuild itself. It provides the
platform's toolchain and, optionally, target defaults, packaging and deployment. Platforms whose SDKs are under
NDA (consoles, for example) ship this way, from their own repositories.

A plugin is a folder holding a `plasmabuild-platform.json` manifest and the .NET assemblies it names. The
[sample plugin](https://github.com/PlasmaEngine/PlasmaBuild/tree/main/examples/SamplePlatformPlugin) is a complete, working example; this guide refers to it
throughout.

## The manifest

```jsonc
{
  "id": "Sample.SampleDevice",        // unique id
  "version": "1.0.0",                 // the plugin's own version
  "pluginApiVersion": "1.0",          // plugin API version it was built against (see below)
  "entryAssembly": "SamplePlatformPlugin.dll",
  "platforms": [ "SampleDevice" ]     // for diagnostics before the plugin loads
}
```

Comments and trailing commas are allowed. PlasmaBuild creates one instance of every public, non-abstract
`IPlatformPlugin` in the entry assembly.

## Where PlasmaBuild finds plugins

PlasmaBuild searches these folders in order. Each can be a plugin folder or hold plugin folders one level down:

1. Folders in the `PLASMABUILD_PLATFORM_PATH` environment variable, separated by the platform's path separator.
2. `.plasmabuild/platforms` in the project.
3. `Platforms/<Name>/PlasmaBuild` in the project, for every platform folder. A platform folder kept in its own
   repository (and checked out into the project) can carry its plugin with it.
4. `~/.plasmabuild/platforms`, where `plasmabuild platforms install <folder or .zip>` installs plugins
   (`--project` installs into the project's `.plasmabuild/platforms` instead).
5. `PlatformPlugins` next to PlasmaBuild.

`plasmabuild platforms list` shows the loaded plugins, their platforms and the SDK status of each platform.

## Building a plugin

Reference the `PlasmaBuild.Sdk` NuGet package, replacing `VERSION` with the PlasmaBuild version the plugin targets
(`plasmabuild --version`). It contains the plugin API: the public surface of
`PlasmaBuild.Core` and `PlasmaBuild.Platforms`.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <!-- Plugins load into their own load context, which needs a deps.json. -->
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
  <ItemGroup>
    <!-- PlasmaBuild provides its assemblies at runtime: compile against them, don't copy them. -->
    <PackageReference Include="PlasmaBuild.Sdk" Version="VERSION" ExcludeAssets="runtime" PrivateAssets="all" />
  </ItemGroup>
  <ItemGroup>
    <None Include="plasmabuild-platform.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
```

PlasmaBuild loads its own assemblies (`PlasmaBuild.*`) for every plugin, so a plugin never ships copies of them.
Other dependencies are loaded from the plugin folder, isolated from other plugins.

After each build, the package checks the plugin's `plasmabuild-platform.json`:

- **PBSDK001**: the manifest has no `pluginApiVersion`.
- **PBSDK002**: `pluginApiVersion` differs from the package's API version. Update the manifest when you update
  the package.

Set `PlasmaBuildPluginManifest` to check a manifest somewhere other than the project folder.

To build against a PlasmaBuild checkout instead of the package (when you change PlasmaBuild and a plugin
together), reference the projects without copying them, and import the package's build files yourself. The
sample does this when built with `-p:UsePlasmaBuildProjects=true`:

```xml
<PropertyGroup>
  <DisableTransitiveProjectReferences>true</DisableTransitiveProjectReferences>
</PropertyGroup>
<ItemGroup>
  <ProjectReference Include="$(PlasmaBuildRoot)src/PlasmaBuild.Core/PlasmaBuild.Core.csproj" Private="false" ExcludeAssets="runtime" />
  <ProjectReference Include="$(PlasmaBuildRoot)src/PlasmaBuild.Platforms/PlasmaBuild.Platforms.csproj" Private="false" ExcludeAssets="runtime" />
</ItemGroup>
<Import Project="$(PlasmaBuildRoot)src/PlasmaBuild.Sdk/build/PlasmaBuild.Sdk.props" />
<Import Project="$(PlasmaBuildRoot)src/PlasmaBuild.Sdk/build/PlasmaBuild.Sdk.targets" />
```

To try the package from a checkout, pack it and add the folder as a package source:

```shell
dotnet pack src/PlasmaBuild.Sdk -o artifacts
dotnet build examples/SamplePlatformPlugin/Plugin -p:RestoreAdditionalProjectSources=$PWD/artifacts
```

## Plugin API versions

`pluginApiVersion` is `major.minor`. PlasmaBuild loads a plugin when its major version equals PlasmaBuild's
and its minor version is not newer:

- The **minor** version goes up when the API only grows (new types, members or optional interfaces). Existing
  plugins keep loading. A plugin built against the newer minor version is refused by older PlasmaBuild releases,
  which lack what it may call.
- The **major** version goes up when a change breaks existing plugins (a member is removed, or its signature or
  meaning changes). Plugins built for another major version are refused with a message that names both versions.

The version is `PlatformPluginApi.Version` in `PlasmaBuild.Core`. `PlasmaBuildPluginApiVersion` in
`src/PlasmaBuild.Sdk/build/PlasmaBuild.Sdk.props` must equal it, and a unit test enforces that. A new PlasmaBuild
release that changes the API bumps both in the same change.

## Extension points

### Platforms and toolchains: `IPlatformPlugin`

`GetPlatforms()` describes each platform with a `PlatformDescriptor`:

- name, display name, architectures;
- groups: source folders named after a group build for every platform in it;
- whether targets support it unless they opt out (`IsSupportedByDefault`; plugin platforms are usually opt-in
  with `SupportedPlatforms.Add(TargetPlatform.FromName("<Name>"))`);
- link type, executable extension and Visual Studio settings.

`CreateSDKs()` returns an `IPlatformSDK` per platform. It detects the SDK (usually from an environment
variable) and creates the `IToolchain` that compiles and links. The sample's SDK reuses the host's toolchain;
a real plugin creates one for its compiler, for a Clang-based compiler usually by deriving from
`ClangToolchainBase` in `PlasmaBuild.Platforms`.

### Target defaults: `IPlatformTargetDefaults`

`ConfigureTarget(target, context)` runs for every target built for the plugin's platforms. It runs after the
target's constructor and before rule extensions, so rules can still change what it sets. Use it for
definitions, libraries or build steps every target on the platform needs. Targets opt out with
`UsePlatformDefaults = false`.

### Packaging: `IPlatformPackagingProvider` and `IPlatformPackager`

A packager turns a linked target into the platform's package format. `CreatePackageSteps(PackageRequest)`
returns build steps that run after the link and after the target's post-build steps, in order. They are part of
the incremental build:

- A step's **inputs** are the files it reads: the target's output, linked libraries, runtime files and data
  files. Changing any of them packages again. A relinked binary counts by its timestamp, so relinking doesn't
  package twice.
- Its **outputs** are the package files. A missing output packages again.
- Its **command** is part of the up-to-date check. A step that runs .NET code through `ManagedAction` still sets
  a command naming every setting that changes the package; `PackageInputs.Fingerprint` makes a short hash of
  them.

`PackageRequest` gives the target, the build context, the toolchain, the primary output and linked libraries.
It also gives the target's `Packaging` settings with paths made absolute: `DataDirectories`, `RuntimeFiles`
and `PackageDirectory`. `PackageInputs.EnumerateFiles` lists the files of data folders in a stable order.

Rules configure packaging through `TargetRules.Packaging`. Common settings (application id, display name,
version, data folders, runtime files, output folder, `Enabled`) are properties. Each packager adds its own
settings class, which rules create with `Packaging.Get<T>()` and packagers read with `TryGet<T>()`:

```csharp
Packaging.DataDirectories.Add("Content");
Packaging.Get<SamplePlatformPlugin.SampleDevicePackageSettings>().CompressData = false;
```

Rule files compile against the loaded plugins, so they can use a plugin's types. Use them in rules that are
only built where the plugin is installed.

A packager decides which targets it packages. The sample packages every executable unless `Packaging.Enabled`
is false, as console platforms usually do; Android packages only targets that opt in.

### Deployment: `IPlatformDeploymentProvider` and `IPlatformDeployer`

`plasmabuild deploy` and `plasmabuild run` use the platform's deployer:

- `DeployAsync` installs the built package on a device (`--device`, or the platform's default device).
- `RunAsync` installs and starts it. It streams the output to `PlatformDeployRequest.Output` until the program
  exits and returns its exit code. Arguments after `--` arrive in `PlatformDeployRequest.Arguments`.

Deployers find the package where their packager writes it, and should tell the user to build first when it is
missing.

## Platform source code

Source files under a `Platforms/<Name>/` folder (`<Name>` is a platform or a group) compile only for that
platform. Platform code kept outside a module's source folder, for example in a separate
`Platforms/<Name>/Source/<Module>` folder, is added with `ModuleRules.AdditionalSourceDirectories`. A root inside
a platform folder builds only for that platform:

```csharp
AdditionalSourceDirectories.Add("Platforms/SampleDevice/Source/Game");
```

## Android packaging

Android packaging is built in, but it is shaped like a plugin (`AndroidPlatformExtension` provides a packager and
a deployer). It is also a fuller example of both.

Targets opt in from their rules, and Android targets must be shared libraries:

```csharp
ConfigureForPlatform(TargetPlatform.Android, () =>
{
    Type = TargetType.SharedLibrary;
    Packaging.ApplicationId = "com.studio.game";
    Packaging.DisplayName = "My Game";
    Packaging.DataDirectories.Add("Data");
    var android = Packaging.Get<PlasmaBuild.Platforms.Android.AndroidPackageSettings>();
    android.Orientation = "landscape";
});
```

Building writes the package next to the library:

- Shipping builds produce an App Bundle (`.aab`); other configurations produce an APK. Override this with
  `AndroidPackageSettings.Format` or `PLASMABUILD_ANDROID_PACKAGE_FORMAT`.
- Packaging needs build-tools 35 or newer, a platform for `TargetSdkVersion`, and a JDK (`JAVA_HOME`, or Android
  Studio's).
- The packager writes the manifest from a template, `ManifestTemplate`, or a default `NativeActivity` manifest.
  It compiles the resource folder and packages the native libraries with `libc++_shared.so`. It aligns them for
  16 KB pages and signs the package.
- Debug and Development builds are signed with the shared debug key, which is created when missing.
- App Bundles and Shipping builds need a release key, which never goes in the repository. Set
  `PLASMABUILD_ANDROID_KEYSTORE`, `PLASMABUILD_ANDROID_KEY_ALIAS` and `PLASMABUILD_ANDROID_KEYSTORE_PASS`
  (and `PLASMABUILD_ANDROID_KEY_PASS` if the key password differs). The matching `AndroidPackageSettings`
  properties work too.
- Passwords can be `env:VARIABLE`, `file:path` or `pass:text`. They reach the signing tools through their
  environment only, and are redacted from build output.
- App Bundles are built with bundletool. Set `PLASMABUILD_ANDROID_BUNDLETOOL` or `BundletoolPath` to a jar.
  Otherwise PlasmaBuild downloads a pinned release once and checks its SHA-256.

`plasmabuild deploy -p Android` installs the package with `adb install`. For an App Bundle, it first makes APKs
for the connected device with bundletool, signed with the debug key. `plasmabuild run -p Android` also starts the
activity, streams the app's log until it exits, and stops the app on Ctrl+C. Run arguments reach the app as the
string intent extra `arguments`.

## Keeping platform names out of a public repository

Code for NDA platforms belongs in their plugins. The `denylist` workflow keeps their names out of this
repository. It reads terms, one per line, from the `PLASMABUILD_DENYLIST` secret. It fails when a tracked file's
path or contents contain one, case-insensitively, without printing the term. Run it locally with
`scripts/check-denylist.sh` or `scripts/check-denylist.ps1`, after setting `PLASMABUILD_DENYLIST`. With no terms
set, the check is skipped with a notice.

## Trying the sample

```shell
dotnet pack src/PlasmaBuild.Sdk -o artifacts
dotnet build examples/SamplePlatformPlugin/Plugin -p:RestoreAdditionalProjectSources=$PWD/artifacts
cd examples/SamplePlatformPlugin/Demo
plasmabuild build SampleDemo --platform SampleDevice
plasmabuild run SampleDemo --platform SampleDevice
```

The plugin build installs the plugin in `Demo/Platforms/SampleDevice/PlasmaBuild`. The demo build compiles with
`SAMPLE_DEVICE=1` (a target default) and packages the program and `Data/` into `SampleDemo.zip`. `run` extracts
the package into `Demo/Saved/SampleDevice` and runs the program there. Use `--device DIR` or `SAMPLE_DEVICE_ROOT` to change the device folder.
