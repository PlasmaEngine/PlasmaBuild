# Modules

A module groups source files and tells PlasmaBuild how to compile them. Add a module when you want to share code or give part of your project different compiler settings. A [target](targets.md) selects the modules for a binary.

## Add a module to Hello

From the [Hello project](README.md#create-a-project) directory, run the following once.

```sh
plasmabuild create module Greeting
```

Open `Source/Greeting/Greeting.module.cs`. The generated rule uses the project root for `SourceDirectory` and resolves include paths from that directory.

```csharp
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class GreetingModule : ModuleRules
{
    public GreetingModule(BuildContext context) : base(context)
    {
        Type = ModuleType.Runtime;
        Language = ModuleLanguage.Cpp;
        SourceDirectory = "Source/Greeting";

        PublicIncludePaths.Add("Public");
        PrivateIncludePaths.Add("Private");

        CppStandard = CppStandard.Cpp20;
    }
}
```

## Expose a function

Append this declaration to `Source/Greeting/Public/Greeting.h`.

```cpp
const char* Greeting();
```

Append the definition to `Source/Greeting/Private/Greeting.cpp`. The template already includes the header.

```cpp
const char* Greeting() { return "Hello from Greeting"; }
```

Inside the constructor in `Source/Hello/Hello.module.cs`, add the following dependency. Use the full **class name**.

```csharp
PrivateDependencies.Add("GreetingModule");
```

Replace the contents of `Source/Hello/Private/Hello.cpp` with this program.

```cpp
#include "Greeting.h"
#include <cstdio>
int main() { std::puts(Greeting()); return 0; }
```

```sh
plasmabuild build Hello
plasmabuild run Hello
```

Expect `Hello from Greeting`. If the compiler cannot find `Greeting.h`, check the dependency in **Hello** and the public include path in **Greeting**. If the linker cannot find the function, check that the definition is in Greeting’s source directory.

## Choose public or private dependencies

- Use `PrivateDependencies` when only your implementation needs a library. Here only `Hello.cpp` includes `Greeting.h`.
- Use `PublicDependencies` when one of your public headers includes the dependency’s headers. Consumers then inherit the settings they need.
- Use [runtime dependencies](runtime-files.md) for files you need beside the finished program.

The next step is optional. [Give Greeting its own library target](targets.md#create-a-static-library) to build it independently.

## ModuleRules

The class name supplies `Name`, and the loader sets `RuleFilePath`. Use [Context](build-context.md) to adapt a rule to a build.

| Property | Meaning |
|---|---|
| `Type`, `Language` | `ModuleType` is Runtime (default), Editor, ThirdParty, Plugin or Test. `ModuleLanguage` is Cpp or CSharp. |
| `Enabled`, `DisabledReason` | Exclude this module for a context and explain why. Targets have the same pair. |
| `SourceDirectory`, `AdditionalSourceDirectories` | Project-relative module root and extra source roots. |
| `PublicDependencies`, `PrivateDependencies` | Use `PublicDependencies.Add("CoreModule")` if the module's headers expose Core. Use private dependencies for implementation details. |
| `PublicIncludePaths`, `PrivateIncludePaths`, `IncludePaths` | Add module-relative folders. The last property reads the combined list. |
| `PublicDefinitions`, `PrivateDefinitions`, `ForcedIncludes` | Add definitions such as `USE_LOG=1` and headers to include in every translation unit. |
| `PublicLibraries`, `PrivateLibraries`, `PublicSystemLibraries`, `PublicFrameworks` | Link libraries, system names and Apple frameworks. Public settings propagate to consumers. |
| `GeneratedOutputType`, `ExportsSymbols` | Select Default, StaticLibrary or SharedLibrary for generated projects and indicate symbol export. |
| `CppStandard`, `CStandard` | Cpp14, Cpp17, Cpp20, Cpp23 or Latest. C uses C11, C17 (default), C23 or Latest. |
| `WarningLevel`, `TreatWarningsAsErrors` | Off, Level1 through Level4 or EnableAll. These two and `CppStandard` inherit target defaults unless explicitly set. `IsWarningLevelSet`, `IsTreatWarningsAsErrorsSet` and `IsCppStandardSet` identify overrides. `ModuleLanguageSettings.Resolve(module, target)` returns the effective values. |
| `EnableExceptions`, `EnableRTTI`, `OptimizeCode` | Exceptions and RTTI start enabled. Override optimization with Disabled, Debug, Development, Shipping, Size or SizeAndSpeed. |
| `PCHUsage`, `PrecompiledHeaderFile`, `SharedPCHHeaderFile` | UseExplicitOrShared or UseSharedPCHs permits a PCH. Supply a real header path. The explicit path wins. None or NoPCHs disables it. |
| `UseUnityBuild`, `UnityBuildExclusions` | Inherit the target setting or override per module. List sources that need individual compilation. |
| `AdditionalCompilerFlags`, `AdditionalLinkerFlags` | Append tool-specific arguments. Guard them by platform. |
| `AssemblySources`, `CollectAssemblySources`, `AdditionalAssemblerFlags`, `HasAssemblySources` | List module-relative assembly files or opt into discovery. Use `.asm` on Windows and `.s` or preprocessed `.S` with Unix drivers. Supply assembler defines separately. The last property reports whether assembly was requested. |
| `RuntimeDependencies` | Add module names or stage files with [runtime dependencies](runtime-files.md). |
| `WebAssemblySettings` | `ModuleWebAssemblySettings` contributes `JsLibraries`, `PreJs`, `PostJs` and `ExportedFunctions` to the final link. `IsEmpty` checks these lists. |

See [native build performance](build-performance.md) for PCH usage and unity exclusions.

## Generated project settings

In Visual Studio projects, `IsCSharpProject` follows `Language`. Set `CSharpVersion` (CSharp10 through CSharp14 or Latest), `TargetFramework` (Net60 through Net90, Net100, NetStandard20 or NetStandard21), `PackageReferences` (`Name/Version`), `AssemblyReferences`, `EnableNullable` and `ImplicitUsings`. Supply your own C# sources. For Qt integration use `UseQt(QtVersion.Qt6, "Core", "Widgets")`, `QtVersion` (None, Qt5, Qt6), `QtModules`, `QtPath`, `EnableMoc`, `EnableUic` and `EnableRcc`. `IsQtProject` follows the Qt version. These settings describe generated projects. The Windows Workbench itself uses PlasmaUI.
