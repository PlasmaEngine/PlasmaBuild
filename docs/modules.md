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

### Sources and dependencies

| Property | Meaning |
|---|---|
| `Name` | Module class name, including the Module suffix. |
| `RuleFilePath` | Path to the rule file supplied by the loader. |
| `Type` | Choose Runtime (default), Editor, ThirdParty, Plugin or Test. |
| `Language` | Choose Cpp or CSharp. |
| `Enabled` | Set to false to exclude this module from a build context. |
| `DisabledReason` | Explain why this module is unavailable. |
| `SourceDirectory` | Set the module source root relative to the project root. |
| `AdditionalSourceDirectories` | Include extra source roots in this module. |
| `PublicDependencies` | List modules required by public headers. Their settings propagate to consumers. |
| `PrivateDependencies` | List modules needed only by this implementation. |
| `RuntimeDependencies` | Declare modules or [files to stage](runtime-files.md) at runtime. |
| `PublicIncludePaths` | Add module-relative include directories visible to consumers. |
| `PrivateIncludePaths` | Add module-relative include directories used only by this module. |
| `IncludePaths` | Read the combined list of include directories. |
| `PublicDefinitions` | Define preprocessor symbols for this module and its consumers. |
| `PrivateDefinitions` | Define symbols for this module alone. |
| `ForcedIncludes` | Include the specified headers in every translation unit. |
| `PublicLibraries` | Link libraries required by this module and its consumers. |
| `PrivateLibraries` | Link libraries used only by this implementation. |
| `PublicSystemLibraries` | Link system libraries by name. |
| `PublicFrameworks` | Link Apple frameworks required by consumers. |
| `GeneratedOutputType` | Choose Default, StaticLibrary or SharedLibrary for generated projects. |
| `ExportsSymbols` | Indicate whether this module exports symbols. |

### Compilation

| Property | Meaning |
|---|---|
| `CppStandard` | Choose Cpp14, Cpp17, Cpp20, Cpp23 or Latest. Inherits the target default. |
| `CStandard` | Choose C11, C17 (default), C23 or Latest. |
| `WarningLevel` | Choose Off, Level1 through Level4 or EnableAll. Inherits the target default. |
| `TreatWarningsAsErrors` | Override the target’s policy for warnings. |
| `IsCppStandardSet` | Check whether the module overrides the C++ standard. |
| `IsWarningLevelSet` | Check whether the module overrides the warning level. |
| `IsTreatWarningsAsErrorsSet` | Check whether the module overrides the warnings-as-errors policy. |
| `EnableExceptions` | Enable C++ exceptions. On by default. |
| `EnableRTTI` | Enable runtime type information. On by default. |
| `OptimizeCode` | Choose Disabled, Debug, Development, Shipping, Size or SizeAndSpeed. |
| `PCHUsage` | Allow precompiled headers with UseExplicitOrShared or UseSharedPCHs. Disable them with None or NoPCHs. |
| `PrecompiledHeaderFile` | Specify the header to precompile for this module. |
| `SharedPCHHeaderFile` | Supply the fallback when no explicit header is set. |
| `UseUnityBuild` | Override the target’s unity build setting. |
| `UnityBuildExclusions` | List source files that must compile individually. |
| `AdditionalCompilerFlags` | Append compiler arguments for the selected toolchain. |
| `AdditionalLinkerFlags` | Append linker arguments for the selected toolchain. |
| `AssemblySources` | List module-relative assembly files. |
| `CollectAssemblySources` | Discover assembly sources automatically. |
| `AdditionalAssemblerFlags` | Supply assembler arguments, including assembler-specific defines. |
| `HasAssemblySources` | Check whether assembly inputs were requested. |
| `WebAssemblySettings` | Contribute JavaScript and exports to the [WebAssembly link](webassembly.md#settings). |

Read the effective language defaults with `ModuleLanguageSettings.Resolve(module, target)`. See [native build performance](build-performance.md) for PCH and unity examples.

## Generated project settings

| Property | Meaning |
|---|---|
| `IsCSharpProject` | Check whether the module language is CSharp. |
| `CSharpVersion` | Choose CSharp10 through CSharp14 or Latest. |
| `TargetFramework` | Choose Net60 through Net90, Net100, NetStandard20 or NetStandard21. |
| `PackageReferences` | Add package references in `Name/Version` format. |
| `AssemblyReferences` | Add assembly references to the generated project. |
| `EnableNullable` | Enable nullable reference types. |
| `ImplicitUsings` | Enable implicit C# namespace imports. |
| `UseQt()` | Configure Qt, for example `UseQt(QtVersion.Qt6, "Core", "Widgets")`. |
| `QtVersion` | Choose None, Qt5 or Qt6. |
| `QtModules` | Select the Qt libraries to use. |
| `QtPath` | Set the Qt installation path. |
| `EnableMoc` | Enable Qt’s meta-object compiler. |
| `EnableUic` | Enable Qt’s user interface compiler. |
| `EnableRcc` | Enable Qt’s resource compiler. |
| `IsQtProject` | Check whether Qt is configured. |

These settings describe generated Visual Studio projects. Supply your own C# sources. The Windows Workbench uses PlasmaUI.
