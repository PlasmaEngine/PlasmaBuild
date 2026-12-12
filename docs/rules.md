# Rule files

PlasmaBuild reads three kinds of C# rule. A **module** describes source code, a **target** builds a binary from modules, and a **workspace** groups targets in an IDE.

## How rules work

Start with the [Hello project](README.md#create-a-project). Follow these guides in order to turn it into a two-target solution, or open the page for the file you need to edit.

| Guide | Example file | What you will do |
| --- | --- | --- |
| 1. [Modules](modules.md) | `Source/Greeting/Greeting.module.cs` | Share a function between modules and choose public or private dependencies. |
| 2. [Targets](targets.md) | `Greetings.target.cs` | Build a static library and link it into Hello. |
| 3. [Workspaces](workspaces.md) | `Tools.workspace.cs` | Generate one IDE solution for both targets. |

## Find the right setting

- [Project settings](project-settings.md) control rule discovery, shared helpers and the minimum version.
- [Build context](build-context.md) lets you vary settings by platform or configuration.
- [Build steps](build-steps.md) run commands before or after a target builds.
- [Runtime files](runtime-files.md) put files and directories beside the program.
- [Platform and packaging settings](platform-settings.md) control the subsystem, bundles, packages and browser output.

## Check your rules

Run `plasmabuild inspect` from the project root to see the discovered rules. A C# error includes the file, line and column. Check the first error before investigating the rest. The [rule API index](rule-reference.md) links to each class and its properties.
