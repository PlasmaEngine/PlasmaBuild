# Runtime files

Declare the files a program needs beside its binary in `RuntimeDependencies` on a [module](modules.md) or [target](targets.md). This keeps the destination relative to the selected platform and configuration.

## Stage a configuration file

Create `Config/Runtime.json` containing `{}` in the Hello project. Put this line inside the `HelloTarget` constructor.

```csharp
RuntimeDependencies.AddFile("Config/Runtime.json", "config.json");
```

Run `plasmabuild build Hello`. On Windows x64 in Development, look for `Binaries/Windows_Development/config.json` beside `Hello.exe`.

## Select files and directories

Sources may be absolute or relative to the project root. Supply destinations relative to the output folder. Choose the method that fits the input.

| Method on `RuntimeDependencies` | What it selects |
| --- | --- |
| `AddFile("Config/Runtime.json", "config.json")` | One file, optionally renamed. |
| `AddDirectory("Data", "Data")` | A directory tree. |
| `AddGlob("Data/*.txt", "Data")` | Files matching a pattern. |
| `Add("GreetingModule")` | A module by name. Use a compile dependency if your code includes its headers. |

The `Files` collection holds `RuntimeFile` records.

### RuntimeFile

| Property | Meaning |
|---|---|
| `Kind` | Select a File, Directory or Glob input. |
| `Source` | Specify an absolute path or one relative to the project root. |
| `Destination` | Set the destination relative to the output directory. |

For generated inputs, see [build steps](build-steps.md). For mobile packages, see [packaging settings](platform-settings.md).
