# Workbench

## Windows Workbench

Open **PlasmaBuild** from Start or run `PlasmaBuildUI.exe .` in the project folder. The Windows download includes the PlasmaUI application. Building the UI from source separately requires access to the private PlasmaUI submodule. CLI users can build the CLI project alone.

1. Use Ctrl+O to open a project or create one from the start screen. In Settings (Ctrl+,), check **PlasmaBuild CLI**. Choose **Browse** or **Find it for me** if the executable is missing. Set the number of simultaneous actions and, optionally, an editor command using `{file}` and `{line}`.
2. On **Project** (Ctrl+2), inspect the dependency graph and select a workspace, target or module. Ctrl+K searches names and commands. Create rules with the new module, target or workspace sheets. F5 reloads rules.
3. Choose target, platform, architecture and configuration. F7 builds, Ctrl+Shift+B rebuilds and Shift+F5 cancels. In **Build** (Ctrl+1), use Actions to inspect timings, Problems to open a diagnostic, Output for the tool log and History for previous runs.
4. In **Project files**, select generators and generate their files. Ctrl+Shift+O opens the IDE chooser. For Visual Studio select the generated launcher and its configuration. F5 in Visual Studio debugs, Ctrl+F5 launches without debugging. **Tools > Options > PlasmaBuild > Build before run** controls the extension's build and output check. The VSIX needs Visual Studio 2022 or newer even when generating a 2019 solution.
5. On **Coordinator** (Ctrl+3) start a local coordinator or connect to `127.0.0.1:5051`. Refresh the status and check the active agent before enabling distributed work. Use **Stop coordinator** for a process started here.

## Workbench command line

Use `PlasmaBuildUI.exe --help` for the installed options. To capture the Project screen headlessly from a project root, run `PlasmaBuildUI.exe --screenshot project.png --size 1280x800 --screen project .`.

| Option | Values or effect |
|---|---|
| `--settings DIR` | Use a settings folder instead of the default `%APPDATA%\PlasmaBuildUI` containing `Settings.json`. |
| `--theme NAME` | Choose dark, light or system. |
| `--screen NAME` | Open start, build, project, coordinator or settings. |
| `--select NAME` | Select a workspace, target or module on Project. |
| `--show NAME` | Open ide, generate, generating, newmodule, newtarget, newworkspace, newproject, palette, problems, actions, output or history. |
| `--run OPERATION` | Actually build, rebuild, clean or generate the selected project files, including in screenshot mode. |
| `--replay FILE` | Replay a saved build log. |
| `--pace MS` | Set the delay between log lines. Defaults to 4 ms. |
| `--coordinator-status FILE` | Read captured `coordinator status --json` output. |
| `--screenshot FILE` | Save a PNG and quit. |
| `--size WIDTHxHEIGHT` | Set the capture size. Defaults to 1440x900. |
| `--after MS` | Delay capture after reading rules. |

## Related guides

- [Platform and SDK selection](sdks.md)
- [Device builds](devices.md)
- [Local and shared cache](cache.md)
- [Coordinator and dashboard](coordinator.md)
