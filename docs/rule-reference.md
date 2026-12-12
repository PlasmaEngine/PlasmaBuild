# Rule API reference

Use the [rule file walkthrough](rules.md) to build a project from scratch. Each class below links directly to its members and examples.

## Discovery and context

Import `PlasmaBuild.Core.Configuration` and `PlasmaBuild.Core.Rules`. Give each rule a public constructor accepting `BuildContext context` and pass it to `base(context)`. The loader supplies `RuleFilePath`. See [BuildContext members](build-context.md#buildcontext-members) and [discovery settings](project-settings.md).

| File | Class | Reference |
| --- | --- | --- |
| `Hello.module.cs` | `HelloModule` | [ModuleRules](modules.md#modulerules) |
| `Hello.target.cs` | `HelloTarget` | [TargetRules](targets.md#targetrules) |
| `Hello.workspace.cs` | `HelloWorkspace` | [WorkspaceRules](workspaces.md#workspacerules) |

## Runtime files and steps

- [RuntimeDependencies and RuntimeFile](runtime-files.md#select-files-and-directories)
- [BuildStep properties](build-steps.md#buildstep-properties)
- [BuildStepContext and BuildStepResult](build-steps.md#run-managed-code)

## Platform settings

- [WindowsTargetSettings and MacTargetSettings](platform-settings.md#windows-and-macos)
- [PackagingSettings and AndroidPackageSettings](platform-settings.md#packaging-and-android)
- [WebAssemblyTargetSettings](platform-settings.md#webassembly)
- [Platform extensions](build-context.md#platform-extensions)
