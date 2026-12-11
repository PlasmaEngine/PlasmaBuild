using FluentAssertions;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Executors;

namespace PlasmaBuild.CLI.Tests;

public sealed class ExecutorIncrementalTests
{
    [Fact]
    public async Task ExecuteAsync_OutputlessPreBuildHook_DoesNotRecompileCurrentOutput()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var source = Path.Combine(tempDirectory, "Source.cpp");
            var output = Path.Combine(tempDirectory, "Source.obj");
            File.WriteAllText(source, "source");
            File.WriteAllText(output, "current-object");
            File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(output, DateTime.UtcNow.AddMinutes(-5));

            var hook = CreateManagedAction("pre-build", outputs: []);
            var compile = CreateShellCopyAction("compile", source, output);
            AddDependency(compile, hook);

            var graph = new ActionGraph();
            graph.AddAction(hook);
            graph.AddAction(compile);

            var result = await new ParallelExecutor(maxParallelism: 1).ExecuteAsync(graph);

            result.Success.Should().BeTrue();
            result.SuccessfulActions.Should().Be(1);
            result.SkippedActions.Should().Be(1);
            compile.Status.Should().Be(ActionStatus.Skipped);
            File.ReadAllText(output).Should().Be("current-object");
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteAsync_GeneratedDependencyChangesWithPreservedTimestamp_RecompilesConsumer()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var source = Path.Combine(tempDirectory, "Source.cpp");
            var generatorInput = Path.Combine(tempDirectory, "Generator.input");
            var generated = Path.Combine(tempDirectory, "Generated.h");
            var output = Path.Combine(tempDirectory, "Source.obj");
            File.WriteAllText(source, "new-object");
            File.WriteAllText(generatorInput, "new-generator-input");
            File.WriteAllText(generated, "old-generated");
            File.WriteAllText(output, "old-object");
            File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(generated, DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(generatorInput, DateTime.UtcNow.AddMinutes(-7));
            File.SetLastWriteTimeUtc(output, DateTime.UtcNow.AddMinutes(-5));

            var generator = CreateManagedAction("generate", [generated], [generatorInput], () =>
            {
                File.WriteAllText(generated, "new-generated");
                File.SetLastWriteTimeUtc(generated, DateTime.UtcNow.AddMinutes(-10));
            });
            var compile = CreateShellCopyAction("compile", source, output);
            AddDependency(compile, generator);

            var graph = new ActionGraph();
            graph.AddAction(generator);
            graph.AddAction(compile);

            var result = await new ParallelExecutor(maxParallelism: 1).ExecuteAsync(graph);

            result.Success.Should().BeTrue();
            result.SuccessfulActions.Should().Be(2);
            result.SkippedActions.Should().Be(0);
            compile.Status.Should().Be(ActionStatus.Completed);
            File.ReadAllText(output).Should().Be("new-object");
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteAsync_FailedAction_DoesNotCommitChangedInputState()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var callbackInvoked = false;
            var stateFile = Path.Combine(tempDirectory, "compile.inputs.state");
            var output = Path.Combine(tempDirectory, "Source.obj");
            File.WriteAllText(stateFile, "previous-state");

            var action = new BuildAction
            {
                Id = "compile",
                Type = ActionType.Compile,
                Description = "compile",
                CommandLine = "managed:compile",
                WorkingDirectory = tempDirectory,
                Inputs =
                [
                    new FileItem
                    {
                        Path = stateFile,
                        ForceOutOfDate = true,
                        IgnoreTimestamp = true,
                        PendingContentState = "changed-state"
                    }
                ],
                Outputs = [new FileItem { Path = output }],
                ManagedAction = (_, _) => Task.FromResult(BuildStepResult.Failed("compile failed")),
                SuccessfulExecutionCallback = _ =>
                {
                    callbackInvoked = true;
                    return Task.CompletedTask;
                }
            };
            var graph = new ActionGraph();
            graph.AddAction(action);

            var result = await new ParallelExecutor(maxParallelism: 1).ExecuteAsync(graph);

            result.Success.Should().BeFalse();
            File.ReadAllText(stateFile).Should().Be("previous-state");
            callbackInvoked.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteAsync_SuccessfulAction_CommitsAsyncIncrementalState()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var callbackState = Path.Combine(tempDirectory, "callback.state");
            var output = Path.Combine(tempDirectory, "Source.obj");
            var action = new BuildAction
            {
                Id = "compile",
                Type = ActionType.Compile,
                Description = "compile",
                CommandLine = "managed:compile",
                WorkingDirectory = tempDirectory,
                Outputs = [new FileItem { Path = output }],
                ManagedAction = (_, _) =>
                {
                    File.WriteAllText(output, "object");
                    return Task.FromResult(BuildStepResult.Succeeded());
                },
                SuccessfulExecutionCallback = _ =>
                {
                    File.WriteAllText(callbackState, "committed");
                    return Task.CompletedTask;
                }
            };
            var graph = new ActionGraph();
            graph.AddAction(action);

            var result = await new ParallelExecutor(maxParallelism: 1).ExecuteAsync(graph);

            result.Success.Should().BeTrue();
            File.ReadAllText(callbackState).Should().Be("committed");
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteAsync_OutputlessShellHook_RunsOnEveryBuild()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var log = Path.Combine(tempDirectory, "hook.log");

            for (var build = 0; build < 2; build++)
            {
                var hook = new BuildAction
                {
                    Id = "hook",
                    Type = ActionType.Custom,
                    Description = "hook",
                    CommandLine = OperatingSystem.IsWindows()
                        ? $"echo run>> \"{log}\""
                        : $"echo run >> \"{log}\"",
                    WorkingDirectory = tempDirectory,
                    Inputs = [],
                    Outputs = []
                };
                var graph = new ActionGraph();
                graph.AddAction(hook);

                var result = await new ParallelExecutor(maxParallelism: 1).ExecuteAsync(graph);

                result.Success.Should().BeTrue();
                result.CachedActions.Should().Be(0);
            }

            File.ReadAllLines(log).Should().HaveCount(2);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static BuildAction CreateManagedAction(
        string id,
        IReadOnlyList<string> outputs,
        IReadOnlyList<string>? inputs = null,
        Action? execute = null) => new()
        {
            Id = id,
            Type = ActionType.Custom,
            Description = id,
            CommandLine = $"managed:{id}",
            WorkingDirectory = Environment.CurrentDirectory,
            Inputs = inputs?.Select(path => new FileItem { Path = path }).ToList() ?? [],
            Outputs = outputs.Select(path => new FileItem { Path = path }).ToList(),
            ManagedAction = (_, _) =>
            {
                execute?.Invoke();
                return Task.FromResult(BuildStepResult.Succeeded());
            }
        };

    private static BuildAction CreateShellCopyAction(string id, string source, string output) => new()
    {
        Id = id,
        Type = ActionType.Compile,
        Description = id,
        CommandLine = OperatingSystem.IsWindows()
            ? $"copy /Y \"{source}\" \"{output}\" > nul"
            : $"cp \"{source}\" \"{output}\"",
        WorkingDirectory = Path.GetDirectoryName(source)!,
        Inputs = [new FileItem { Path = source }],
        Outputs = [new FileItem { Path = output }]
    };

    private static void AddDependency(BuildAction action, BuildAction dependency)
    {
        action.Dependencies.Add(dependency);
        dependency.Dependents.Add(action);
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
