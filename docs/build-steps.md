# Build steps

A build step runs a command before or after a target builds. Declare the files it reads and writes, and PlasmaBuild skips it when they have not changed.

## Write a file after linking

On Windows, create `Config/Runtime.json` containing `{}` in the Hello project. Build Hello once to create `Binaries`. Add this step to the constructor in `Hello.target.cs`.

```csharp
PostBuildSteps.Add(new BuildStep
{
    Description = "Copy runtime configuration",
    Command = "type Config\\Runtime.json > Binaries\\Runtime.json",
    Inputs = { "Config/Runtime.json" },
    Outputs = { "Binaries/Runtime.json" }
});
```

## Check incremental execution

Run `plasmabuild build Hello` and check `Binaries/Runtime.json`. Run `plasmabuild explain Hello`. With unchanged inputs the step should be skipped. Edit the source JSON and build again. A post-build step also depends on the target binary. A command that preserves the original file timestamp can leave the output older than the executable and cause repeated runs.

**A step without outputs runs on every build.** PlasmaBuild cannot tell whether it is up to date. Declare real output paths to make a step incremental.

## BuildStep properties

| Property | What it sets |
| --- | --- |
| `Description` | The text shown while the step runs. Required. |
| `Command` | The command line. Required. It is also part of the up-to-date check, so changing it runs the step again. |
| `ManagedAction` | C# code to run instead of starting a process. |
| `Inputs` | List files read by the step. A newer input triggers another run. |
| `Outputs` | List generated files. Missing outputs trigger another run. |
| `WorkingDirectory` | Set the directory in which the command runs. |
| `Environment` | Supply extra environment variables to the command. |
| `ContinueOnError` | Carry on with the build when the step fails. |

A pre-build step that generates source files should list them as outputs. They can then be compiled in the same build, and only the actions that use them run again when the step does.

## Run managed code

For in-process work, set `ManagedAction` to a callback taking a `BuildStepContext` (working directory and environment) and a cancellation token. Keep `Command` as a stable identifier. Return a task with `BuildStepResult.Succeeded()` or `BuildStepResult.Failed(message)`.

### BuildStepContext

| Property | Meaning |
|---|---|
| `WorkingDirectory` | Directory in which the step runs. |
| `Environment` | Environment variables available to the callback. |

### BuildStepResult

| Property | Meaning |
|---|---|
| `Success` | Whether the step succeeded. |
| `ExitCode` | Numeric result of the step. |
| `StandardOutput` | Text produced on standard output. |
| `StandardError` | Text produced on standard error. |

For a simple copy beside the executable, use [runtime files](runtime-files.md).
