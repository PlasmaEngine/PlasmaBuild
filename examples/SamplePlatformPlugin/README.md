# Sample platform plugin

A minimal PlasmaBuild platform plugin. It adds a `SampleDevice` platform whose "device" is a local folder, so it
runs anywhere:

- `Plugin/` is the plugin. It provides the platform, an SDK that reuses the host's toolchain, a target default,
  a packager that zips the program and its data, and a deployer that installs and runs the package.
- `Demo/` is a small project that builds for the plugin's platform.

Start at the repository root with the .NET 10 SDK, a host C++ compiler and a matching `plasmabuild` on PATH. The plugin build installs the manifest and assembly in the demo's `Platforms/SampleDevice/PlasmaBuild` folder.

```shell
dotnet pack src/PlasmaBuild.Sdk -o artifacts
dotnet build examples/SamplePlatformPlugin/Plugin -p:RestoreAdditionalProjectSources=$PWD/artifacts
cd examples/SamplePlatformPlugin/Demo
plasmabuild platforms list
plasmabuild build SampleDemo --platform SampleDevice
plasmabuild run SampleDemo --platform SampleDevice
```

Use `--device DIR` to choose a staging folder. The default is `SAMPLE_DEVICE_ROOT` or `Saved/SampleDevice`. Expect `Hello from the sample device.` and a message from the packaged data file. If SampleDevice is missing, check the current folder and the plugin build output for PBSDK001 or PBSDK002.

Build the plugin with `-p:UsePlasmaBuildProjects=true` to compile it against this repository's projects instead
of the package. See [docs/plugins.md](../../docs/plugins.md) for the plugin author guide.
