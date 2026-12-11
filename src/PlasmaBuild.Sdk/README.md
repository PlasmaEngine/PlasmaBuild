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
  <PackageReference Include="PlasmaBuild.Sdk" Version="VERSION" ExcludeAssets="runtime" PrivateAssets="all" />
</ItemGroup>
```

The package defines the MSBuild property `PlasmaBuildPluginApiVersion` and, after each build, checks that the
plugin's `plasmabuild-platform.json` declares that `pluginApiVersion`.

Use the SDK version that matches the PlasmaBuild release the plugin targets. See `docs/plugins.md` in the
PlasmaBuild repository for the plugin author guide.
