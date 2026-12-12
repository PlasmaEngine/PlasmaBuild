# Workspaces

A workspace lists the targets that belong in an IDE solution. You can keep several workspaces in one repository, for example a tools solution and a smaller solution for a single program. Build and run commands select a target.

## Generate a solution for two targets

Start with the [Hello executable and Greetings library](targets.md#create-a-static-library). From their project root, run the first command once. Regenerate the solution after changing its rules.

```sh
plasmabuild create workspace Tools --target Hello --target Greetings
plasmabuild generate workspace --workspace Tools --ide vs2022
```

Open `Tools.sln`. PlasmaBuild generates a workspace project with both targets and their modules. Choose the executable target to run the program. For other generators, check `plasmabuild generate list` and the [IDE guide](ide.md).

## Edit the target list

The generated `Tools.workspace.cs` uses full target class names. To include another existing target, add another `TargetNames.Add(...)` call inside the constructor.

```csharp
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class ToolsWorkspace : WorkspaceRules
{
    public ToolsWorkspace(BuildContext context) : base(context)
    {
        TargetNames.Add("HelloTarget");
        TargetNames.Add("GreetingsTarget");
    }
}
```

PlasmaBuild also includes targets named in a selected target’s `RuntimeTargets`. If a target is missing, use `plasmabuild inspect` from the project root to check discovery, its name and its platform. Regenerate after editing.

## WorkspaceRules

| Member | Use |
| --- | --- |
| `Name` | Derived by removing the final `Workspace` from the class name. Use `Tools` on the command line. |
| `TargetNames` | Append target class names in the constructor. |
| `RuleFilePath` | Path supplied by the rule loader. |
| `Context` | Protected [build context](build-context.md) passed to `base(context)`. |

To write a compilation database for the same workspace, run `plasmabuild generate compile-commands --workspace Tools`.
