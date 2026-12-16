# macOS builds and release checks

Use the [Mac installation guide](README.md#macos) to set up the CLI and Xcode. The supported host is Apple Silicon with full Xcode. The Windows Workbench is separate from the CLI. iOS remains experimental.

## Build and run

```sh
plasmabuild create project Hello
cd Hello
plasmabuild build Hello
plasmabuild run Hello
plasmabuild generate workspace
xcodebuild -workspace Hello.xcworkspace -scheme Hello -configuration Development build
```

Open `Hello.xcworkspace` to work in Xcode. Run `plasmabuild clean Hello -p Mac -c Development` to remove external build products. Use `plasmabuild rebuild Hello` to clean and rebuild with the cache enabled.

## Architectures and bundles

The default architecture follows the host, including when the Intel CLI runs through Rosetta on Apple Silicon. For Intel output use `plasmabuild build Hello --arch X64`. The default Development outputs are `Binaries/Mac_Development/Hello` for arm64 and `Binaries/Mac_X64_Development/Hello` for x86_64.

To build a universal application, add these settings to the constructor in `Hello.target.cs`.

```csharp
MacSettings.UniversalBinary = true;
MacSettings.AppBundle = true;
MacSettings.BundleIdentifier = "com.example.Hello";
```

Build again and inspect the result on Apple Silicon.

```sh
plasmabuild build Hello
lipo -archs Binaries/Mac_Development/Hello.app/Contents/MacOS/Hello
plutil -lint Binaries/Mac_Development/Hello.app/Contents/Info.plist
```

Use your own identifier for distribution. See [platform settings](platform-settings.md) for frameworks, resources and Info.plist options. The CLI release signing settings do not sign applications built with PlasmaBuild.

## Release validation

The original 16 December 2026 audit found 12 test failures, a Windows-only console template and two Xcode build failures. The regression checks now cover these paths. Run the following from the repository root with the .NET 10 SDK and Xcode.

```sh
dotnet test PlasmaBuild.CrossPlatform.slnf -c Release
bash scripts/package-macos.sh osx-arm64 artifacts/mac-check
bash scripts/tests/test-macos.sh artifacts/mac-check/*-macOS-arm64.tar.gz
```

Repeat for osx-x64 on a host that can run Intel programs. The archive test uses a temporary home directory. It exercises installation, upgrade, removal, SDK discovery, a runnable console template, incremental and cached builds, dSYM identifiers, Xcode projects and workspaces, static and shared libraries, Objective-C and Objective-C++, universal builds and bundle resources.

The local validation machine ran macOS 27.2.1 with Xcode 27.2, Apple Clang 21 and .NET SDK 10.0.404. Both CLI archives ran on Apple Silicon. The x64 CLI used Rosetta. The default 13.3 deployment target applies to compiled programs.

Before broadening support, repeat on physical Intel hardware, the oldest intended host and Xcode versions, and a Command Line Tools-only installation. Verify indexing, breakpoints and launch in the Xcode GUI. For public distribution, check Developer ID signing and notarization, then test a browser-downloaded archive on a clean Mac without the .NET SDK.
