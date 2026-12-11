# Sample platform plugin

A minimal PlasmaBuild platform plugin. It adds a `SampleDevice` platform whose "device" is a local folder, so it
runs anywhere:

- `Plugin/` is the plugin. It provides the platform, an SDK that reuses the host's toolchain, a target default,
  a packager that zips the program and its data, and a deployer that installs and runs the package.
- `Demo/` is a small project that builds for the plugin's platform.

```shell
dotnet pack src/PlasmaBuild.Sdk -o artifacts
dotnet build examples/SamplePlatformPlugin/Plugin -p:RestoreAdditionalProjectSources=$PWD/artifacts
cd examples/SamplePlatformPlugin/Demo
plasmabuild build SampleDemo --platform SampleDevice
plasmabuild run SampleDemo --platform SampleDevice -- --level "two words"
```

Build the plugin with `-p:UsePlasmaBuildProjects=true` to compile it against this repository's projects instead
of the package. See [docs/plugins.md](../../docs/plugins.md) for the plugin author guide.
