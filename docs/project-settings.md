# Project settings

Run `plasmabuild inspect` from your project root to see which modules, targets and workspaces PlasmaBuild discovers. Rule files contain executable C# code. Review unfamiliar rules and plugins before inspecting or building them.

## Share helpers

Put common C# helpers in a file ending in `.pb.cs` anywhere in the discovered rule tree. For example, create `ProjectDefaults.pb.cs` next to `Hello.target.cs`.

```csharp
internal static class ProjectDefaults
{
    public const string LogDefinition = "ENABLE_LOGGING=1";
}
```

In a module constructor, call `PrivateDefinitions.Add(ProjectDefaults.LogDefinition);`. Each rule that uses the helper must be able to discover it.

## Ignore directories

Create `.plasmabuildignore` in the directory whose descendants you want to filter. For example, this skips the top-level scratch directory and ignores vendor content except the Shared folder.

```text
/Scratch/
Vendor/*
!Vendor/Shared/
```

Use `Vendor/` to skip whole directories, a leading `/` to anchor a pattern, `**` across directories and `!` to re-include a path. Later and deeper patterns win. Re-include the parent first because skipped folders are never entered.

Discovery skips `Intermediate`, `Binaries`, `.git`, `.vs`, `.vscode`, `.idea`, `.plasmabuild` and `node_modules` by default. Top-level `Output` is reserved for staging.

## Require a minimum version

Create `plasmabuild.json` in the project root. PlasmaBuild checks the nearest file in the rules directory or its parents before compiling any rule.

```json
{ "minimumVersion": "1.0.0" }
```

If the check fails, compare `plasmabuild --version` with the requirement and [update your installation](README.md#install).
