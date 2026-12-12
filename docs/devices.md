# Device builds

## Android

For Android, use a SharedLibrary target with Android in `SupportedPlatforms` and opt into packaging. Choose `Packaging.ApplicationId` and `Packaging.Enabled = true`. Use a native entry point suitable for the chosen activity. APK is the normal development format. Shipping defaults to an App Bundle. Set `PLASMABUILD_ANDROID_PACKAGE_FORMAT` to override it and `PLASMABUILD_ANDROID_BUNDLETOOL` to the bundletool jar. For release signing set `PLASMABUILD_ANDROID_KEYSTORE`, `PLASMABUILD_ANDROID_KEY_ALIAS`, `PLASMABUILD_ANDROID_KEYSTORE_PASS` and, if different, `PLASMABUILD_ANDROID_KEY_PASS` outside source control. Check `adb devices` and replace SERIAL with a connected device.

```shell
plasmabuild build Mobile -p Android -a ARM64
plasmabuild deploy Mobile -p Android -a ARM64 --device SERIAL
plasmabuild run Mobile -p Android -a ARM64 --device SERIAL
```

## WebAssembly

For WebAssembly add `SupportedPlatforms.Add(TargetPlatform.WebAssembly)` if the target restricts platforms. Set `PLASMABUILD_EMSCRIPTEN_COMPILER=emcc` to use the driver for compilation. `EMSDK_NODE` and `EMSDK_PYTHON` identify emsdk tools. Set `PLASMABUILD_WASM_PORT` for a fixed server port. Browser builds with threads need cross-origin isolation. Use the supplied server or the configuration examples written by deploy. Node runs need a non-Shipping program that can run without browser APIs.

```shell
plasmabuild build Hello -p WebAssembly
plasmabuild run Hello -p WebAssembly --device serve
```

Stop the server with Ctrl+C before switching builds. Use `--device browser` to open the page automatically. For publication, build Shipping before deploying that configuration.

```shell
plasmabuild build Hello -p WebAssembly -c Shipping
plasmabuild deploy Hello -p WebAssembly -c Shipping --output site
```

See [platform and SDK selection](sdks.md) and [WebAssembly builds](webassembly.md) for setup.
