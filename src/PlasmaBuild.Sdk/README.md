# PlasmaBuild.Sdk

The SDK for PlasmaBuild platform plugins. It contains the `PlasmaBuild.Core` and `PlasmaBuild.Platforms`
assemblies that plugins implement (`IPlatformPlugin`, `IPlatformSDK`, `IToolchain`, `IPlatformPackager`,
`IPlatformDeployer`) and build against.

```xml
<PropertyGroup>
  <EnableDynamicLoading>true</EnableDynamicLoading>
</PropertyGroup>
<ItemGroup>
  <!-- PlasmaBuild supplies these assemblies when it loads the plugin. -->
  <PackageReference Include="PlasmaBuild.Sdk" Version="1.0.0" ExcludeAssets="runtime" PrivateAssets="all" />
</ItemGroup>
```

The package defines the MSBuild property `PlasmaBuildPluginApiVersion` and, after each build, checks that the
plugin's `plasmabuild-platform.json` declares that `pluginApiVersion`.

Match the package version to the PlasmaBuild release. Download the SDK package from [Releases](https://github.com/PlasmaEngine/PlasmaBuild/releases) and add its directory as a NuGet source, or follow the [sample plugin](https://github.com/PlasmaEngine/PlasmaBuild/tree/main/examples/SamplePlatformPlugin) to pack it locally. See the [plugin author guide](https://github.com/PlasmaEngine/PlasmaBuild/blob/main/docs/plugins.md) for discovery, manifest fields and API compatibility.
