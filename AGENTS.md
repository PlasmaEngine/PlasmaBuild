# Repository Guidelines

## Project Overview

PlasmaBuild is a .NET-based build system for C and C++ projects. It uses C# rule files to define modules, targets, and workspaces, and supports cross-platform, incremental, optimized, and distributed builds through a command-line interface and graphical tools.

## Project Structure & Module Organization

The repository is organized around `PlasmaBuild.sln`. Production C# projects live under `src/`: `PlasmaBuild.Core` contains rules and graph logic, `PlasmaBuild.Platforms` provides toolchains, `PlasmaBuild.Executors` runs build actions, `PlasmaBuild.Optimizations` implements PCH/unity features, and `PlasmaBuild.CLI` exposes commands. Distributed-build and dashboard code are separate projects in the same directory. Unit tests are in `tests/PlasmaBuild.Core.Tests`. Example rule files and the C++ sample game live in `examples/`; keep public headers under `Source/<Module>/Public` and implementations under `Private`.

## Build, Test, and Development Commands

Run commands from the repository root:

```powershell
dotnet restore PlasmaBuild.sln
dotnet build PlasmaBuild.sln
dotnet test PlasmaBuild.sln
dotnet run --project src/PlasmaBuild.CLI -- --help
dotnet pack src/PlasmaBuild.CLI -o artifacts
```

`restore` resolves centrally managed packages, `build` compiles all solution projects, and `test` runs the xUnit suite. The final commands exercise the CLI locally and produce an installable tool package. For coverage, use `dotnet test --collect:"XPlat Code Coverage"`.

### Workbench

The Workbench (`PlasmaBuildUI.exe`, Windows only) is a C++ PlasmaUI application in `src/PlasmaBuild.Workbench`, a PlasmaBuild project of its own; PlasmaUI is the `ThirdParty/PlasmaUI` submodule (`git submodule update --init --recursive`). Build it and its headless model tests with the CLI from this repository, run from `src/PlasmaBuild.Workbench`:

```powershell
dotnet run --project ../PlasmaBuild.CLI -- build PlasmaBuildUI --platform Windows --arch X64 --configuration Development
dotnet run --project ../PlasmaBuild.CLI -- build PlasmaBuildUITests --platform Windows --arch X64 --configuration Development
./Binaries/Windows_Development/PlasmaBuildUITests.exe -noGui -noSave -run -close -nocolor
```

`PlasmaBuildUI.exe --screenshot out.png --size 1280x800 [project] [--screen build|project|coordinator|settings] [--replay events --show tab]` renders a picture without opening a window; use it for screenshots of Workbench changes. `--show` also takes a sheet (`ide`, `generate`, `generating`, `newmodule`, `palette`; `--help` lists them all), and `--run generate` generates what the Project files sheet has ticked before the picture is taken. `scripts/Publish-WindowsGui.ps1` builds the Shipping configuration and copies it with its libraries for packaging. Keep the UI-free model in `PlasmaBuildUIModel` with tests in `PlasmaBuildUITests`, and the views in `PlasmaBuildUI`.

## Coding Style & Naming Conventions

C# targets .NET 10 with C# 14, nullable reference types, and implicit usings enabled. Use four-space indentation, file-scoped namespaces, PascalCase for public members and types, camelCase for locals and parameters, and descriptive XML documentation for public APIs. Follow existing C++ style: four spaces, braces on the next line, PascalCase types/functions, and `m_`-prefixed fields. Build-rule filenames must use `Name.module.cs`, `Name.target.cs`, or `Name.workspace.cs`; matching classes use names such as `CoreModule` and `ExampleGameTarget`. Run `dotnet format PlasmaBuild.sln` before submitting broad C# formatting changes.

## Testing Guidelines

Tests use xUnit, FluentAssertions, and Moq. Add focused tests beside related coverage in `tests/PlasmaBuild.Core.Tests`, name files `<Subject>Tests.cs`, and name methods by behavior, such as `DefaultValues_AreSetCorrectly`. Cover success, invalid-input, and dependency-resolution paths. There is no enforced percentage threshold; new behavior and regressions should have tests.

## Commit & Pull Request Guidelines

History favors short, present-tense summary lines (for example, `Fix packaging`). Keep commits scoped to one logical change and avoid committing generated `bin/`, `obj/`, or `artifacts/` content. Pull requests should explain the problem and solution, list verification commands, link relevant issues, and note platform/toolchain effects. Include screenshots only for dashboard or Workbench UI changes.
