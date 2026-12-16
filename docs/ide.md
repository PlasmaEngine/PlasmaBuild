# IDEs and the Workbench

PlasmaBuild writes the project files your IDE needs from your rules. You edit and debug in the IDE; PlasmaBuild does the building.

## Generate project files

Run `plasmabuild generate list` to check availability and output files. Open the generated .sln (2019/2022), .slnx (2026) or .code-workspace (VS Code). Rider and CMake both write CMakeLists.txt, so choose one per directory.

```sh
# One target
plasmabuild generate project --ide vs2022 --target MyGame

# Every target of a workspace
plasmabuild generate workspace --ide vs2022 --workspace MyGame
```

| IDE | `--ide` | Describes |
| --- | --- | --- |
| Visual Studio | `vs2019`, `vs2022`, `vs2026` | Windows builds, with launchers for other platforms. |
| Rider | `rider` | The machine it runs on. |
| VS Code | `vscode` | The machine it runs on. |
| CMake | `cmake` | The machine it runs on. |
| Xcode | `xcode` | Mac builds. |

Generate again after you add a module or target, or change settings that IntelliSense depends on, such as include paths and definitions. Generating does not cause the next build to relink.

## Visual Studio

The generated solution holds your source, organised by module, and a launcher project for each target and platform. Building in Visual Studio calls PlasmaBuild.

### The extension

The Visual Studio extension comes with the Windows installer and the ZIP. With it, pressing F5 or Ctrl+F5 does this:

1. Takes the launcher project you selected.
2. Runs PlasmaBuild's incremental build for it.
3. Checks that the build succeeded and the executable exists. A failed or cancelled build is never launched.
4. Starts the program under the native debugger, or without it for Ctrl+F5.

This is controlled by **Tools > Options > PlasmaBuild > Build before run**, which is on by default. It applies even when Visual Studio itself is set to never build before launching.

For Android targets, PlasmaBuild produces the package and Visual Studio handles device selection, deployment and attaching the debugger.

### Which PlasmaBuild the solution uses

Generated projects look for the CLI in this order:

1. The executable named by `PLASMABUILD_EXECUTABLE`.
2. `%PLASMA_BUILD_DIR%\plasmabuild.exe`, which the installer sets.
3. `Data\Tools\PlasmaBuild\plasmabuild.exe` inside the workspace.
4. `plasmabuild` on your `PATH`.

If the PlasmaBuild output pane reports `PBVS1006`, update the VSIX if the solution uses newer metadata, or regenerate an older solution. The extension requires Visual Studio 2022 or later.

## Rider

```sh
plasmabuild generate project --ide rider --target MyGame
```

Rider opens a generated CMake project and uses it for indexing, navigation, code completion and run configurations. Its Build, Rebuild, Clean and Run actions call PlasmaBuild and pass on the configuration you selected.

## VS Code

```sh
plasmabuild generate project --ide vscode --target MyGame
```

PlasmaBuild detects your compiler and SDK and writes the settings to match. It merges them into the files you already have in `.vscode` and keeps your own settings.

## CMake

```sh
plasmabuild generate project --ide cmake --target MyGame
```

This writes a CMake project that builds natively with CMake, for tools that need one. The Rider generator writes a similar project that builds through PlasmaBuild.

## Xcode

```sh
plasmabuild generate project --ide xcode --target MyGame
```

On macOS the default generator is Xcode. Open the generated `.xcworkspace` and select a target scheme. To build from Terminal use `xcodebuild -workspace MyGame.xcworkspace -scheme MyGame -configuration Development build`. Xcode Clean can leave external build products intact. Use `plasmabuild clean MyGame -p Mac -c Development` to remove them.
Builds run through PlasmaBuild, and compiler warnings and errors appear in the issue navigator.

## clangd and analysis tools

Generate a standard `compile_commands.json` for clangd-based editors, static analysers and other tools.

```sh
plasmabuild generate compile-commands --workspace MyGame --platform Windows --configuration Development
```

Use `--target` for one target, `--arch` for an architecture and `--output` for another location. The file goes in the project root by default.

## The Workbench

The Windows Workbench uses PlasmaUI and runs the CLI. See [Workbench controls and shortcuts](operations.md#windows-workbench) for setup, project files, builds and replay. Building it from source requires access to the private PlasmaUI submodule. It comes with the Windows installer and the ZIP, as `PlasmaBuildUI.exe`.

- The top bar states the build it will run: target, platform, architecture and configuration.
- A live timeline shows each action as it runs and which were restored from the cache.
- When a build fails, the first error is at the top with its file and line. Problems are grouped by file.
- The Project screen draws the target dependency graph, resolved the way the CLI resolves it.
- Earlier builds are kept for each project.
- `Ctrl`+`K` opens a command palette. There is a dark and a light theme.

The Workbench can also create projects and rules, and generate and open IDE projects.
