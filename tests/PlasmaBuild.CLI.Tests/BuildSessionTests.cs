using System.Text.Json;
using PlasmaBuild.CLI.Reporting;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using Spectre.Console;

namespace PlasmaBuild.CLI.Tests;

[Collection(ConsoleCollection.Name)]
public sealed class BuildSessionTests : IDisposable
{
    private const string SharedWarning = @"C:\src\Shared.h(4): warning C4101: 'unused': unreferenced local variable";
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildSessionTests-{Guid.NewGuid():N}");
    private readonly BuildContext _context;

    public BuildSessionTests()
    {
        Directory.CreateDirectory(_root);
        _context = new BuildContext
        {
            Platform = TargetPlatform.Windows,
            Architecture = TargetArchitecture.X64,
            Configuration = BuildConfiguration.Development,
            ProjectRoot = _root,
            IntermediateDirectory = Path.Combine(_root, "Intermediate"),
            OutputDirectory = Path.Combine(_root, "Binaries")
        };
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task RunAsync_Success_WritesResultJsonAndTraceAndPrintsEachWarningOnce()
    {
        var game = new GameTarget(_context);
        var graph = Graph("Game", ("Compile A.cpp", ActionType.Compile), ("Compile B.cpp", ActionType.Compile), ("Link Game.exe", ActionType.Link));
        var executor = new FakeExecutor(action => Succeed(action, action.Type == ActionType.Compile
            ? $"{action.Description[8..]}\n{SharedWarning}\n"
            : "LINK : warning LNK4098: defaultlib 'LIBCMT' conflicts with use of other libs"));
        var resultPath = Path.Combine(_root, "out", "result.json");
        var tracePath = Path.Combine(_root, "out", "trace.json");
        using var console = new CapturedConsole();

        var exitCode = await BuildSession.RunAsync(
            new BuildSessionOptions { ResultJsonPath = resultPath, TracePath = tracePath, Verbosity = OutputVerbosity.Normal },
            Build(executor, (game, graph)));

        exitCode.Should().Be(0);
        console.Lines.Count(line => line.Contains("C4101")).Should().Be(1);
        console.Lines.Should().Contain(line => line.Contains("warning LNK4098"));
        console.Text.Should().NotContain("BUILD FAILED");

        using var result = JsonDocument.Parse(File.ReadAllText(resultPath));
        var root = result.RootElement;
        root.GetProperty("schemaVersion").GetInt32().Should().Be(1);
        root.GetProperty("command").GetString().Should().Be("build");
        root.GetProperty("success").GetBoolean().Should().BeTrue();
        root.GetProperty("exitCode").GetInt32().Should().Be(0);
        root.GetProperty("target").GetString().Should().Be("Game");
        root.GetProperty("platform").GetString().Should().Be("Windows");
        root.GetProperty("configuration").GetString().Should().Be("Development");
        root.GetProperty("counts").GetProperty("executed").GetInt32().Should().Be(3);
        root.GetProperty("counts").GetProperty("compiled").GetInt32().Should().Be(2);
        root.GetProperty("counts").GetProperty("linked").GetInt32().Should().Be(1);
        root.GetProperty("counts").GetProperty("warnings").GetInt32().Should().Be(2);
        root.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetProperty("code").GetString())
            .Should().Equal("C4101", "LNK4098");
        root.GetProperty("errors").GetArrayLength().Should().Be(0);
        var target = root.GetProperty("targets").EnumerateArray().Single();
        target.GetProperty("status").GetString().Should().Be("succeeded");
        target.GetProperty("type").GetString().Should().Be("Executable");
        root.GetProperty("outputs").EnumerateArray().Select(output => Path.GetFileName(output.GetString()))
            .Should().Equal("Game.exe");
        root.TryGetProperty("plannedActions", out _).Should().BeFalse();

        using var trace = JsonDocument.Parse(File.ReadAllText(tracePath));
        var actions = trace.RootElement.GetProperty("traceEvents").EnumerateArray()
            .Where(e => e.GetProperty("ph").GetString() == "X" && e.GetProperty("cat").GetString() != "target")
            .ToList();
        actions.Select(e => e.GetProperty("name").GetString()).Should().BeEquivalentTo("Compile A.cpp", "Compile B.cpp", "Link Game.exe");
        actions.Should().OnlyContain(e => e.GetProperty("pid").GetInt32() == 1 && e.GetProperty("tid").GetInt32() == 1,
            "the fake executor runs one action at a time, so the first worker slot is reused");
    }

    [Fact]
    public async Task RunAsync_FailedTargets_RecordErrorsAndPrintBuildFailedOnceAtTheEnd()
    {
        var core = new CoreTarget(_context);
        var game = new GameTarget(_context);
        var coreGraph = Graph("Core", ("Compile Core.cpp", ActionType.Compile));
        var gameGraph = Graph("Game", ("Link Game.exe", ActionType.Link));
        var executor = new FakeExecutor(action => action.Type == ActionType.Compile
            ? Fail(action, 2, @"C:\src\Core.cpp(9,3): error C2065: 'y': undeclared identifier")
            : Fail(action, 3, "the linker crashed"));
        var resultPath = Path.Combine(_root, "result.json");
        using var console = new CapturedConsole();

        var exitCode = await BuildSession.RunAsync(
            new BuildSessionOptions { ResultJsonPath = resultPath, Verbosity = OutputVerbosity.Normal },
            Build(executor, (core, coreGraph), (game, gameGraph)));

        exitCode.Should().Be(1);
        console.Lines.Count(line => line.Contains("BUILD FAILED")).Should().Be(1);
        console.Lines[^1].Should().StartWith("BUILD FAILED (2 error(s), 0 warning(s),");

        using var result = JsonDocument.Parse(File.ReadAllText(resultPath));
        var root = result.RootElement;
        root.GetProperty("success").GetBoolean().Should().BeFalse();
        root.GetProperty("target").GetString().Should().Be("Game");
        var errors = root.GetProperty("errors").EnumerateArray().ToList();
        errors.Select(error => error.GetProperty("code").GetString()).Should().Equal("C2065", "PB0001");
        errors[0].GetProperty("file").GetString().Should().Be(@"C:\src\Core.cpp");
        errors[0].GetProperty("line").GetInt32().Should().Be(9);
        errors[0].GetProperty("column").GetInt32().Should().Be(3);
        errors[1].GetProperty("message").GetString().Should().Be("Link Game.exe failed with exit code 3");
        var targets = root.GetProperty("targets").EnumerateArray().ToList();
        targets.Select(target => target.GetProperty("name").GetString()).Should().Equal("Core", "Game");
        targets.Should().OnlyContain(target => target.GetProperty("status").GetString() == "failed");
        targets[0].GetProperty("failedActions").EnumerateArray().Single().GetProperty("exitCode").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task RunAsync_DryRun_PlansWithoutExecutingAndReportsReasons()
    {
        var game = new GameTarget(_context);
        var graph = Graph("Game", ("Compile A.cpp", ActionType.Compile));
        var executor = new FakeExecutor(_ => throw new InvalidOperationException("A dry run must not execute actions."));
        var resultPath = Path.Combine(_root, "result.json");
        using var console = new CapturedConsole();

        var exitCode = await BuildSession.RunAsync(
            new BuildSessionOptions { ResultJsonPath = resultPath, DryRun = true, Verbosity = OutputVerbosity.Normal },
            Build(executor, (game, graph)));

        exitCode.Should().Be(0);
        executor.Calls.Should().Be(0);
        console.Text.Should().Contain("Dry run for Game: 1 of 1 action(s) would run");
        console.Text.Should().Contain("run  Compile A.cpp");
        console.Text.Should().Contain("output missing:");
        console.Lines[^1].Should().Be("Dry run: 1 of 1 action(s) would run; nothing was executed.");

        using var result = JsonDocument.Parse(File.ReadAllText(resultPath));
        var root = result.RootElement;
        root.GetProperty("dryRun").GetBoolean().Should().BeTrue();
        root.GetProperty("counts").GetProperty("wouldRun").GetInt32().Should().Be(1);
        root.GetProperty("targets").EnumerateArray().Single().GetProperty("status").GetString().Should().Be("wouldRun");
        var planned = root.GetProperty("plannedActions").EnumerateArray().Single();
        planned.GetProperty("description").GetString().Should().Be("Compile A.cpp");
        planned.GetProperty("reason").GetString().Should().Be("MissingOutput");
    }

    [Fact]
    public async Task RunAsync_EmitEvents_WritesBuildResultEventLast()
    {
        var game = new GameTarget(_context);
        var graph = Graph("Game", ("Compile A.cpp", ActionType.Compile));
        using var console = new CapturedConsole();

        var exitCode = await BuildSession.RunAsync(
            new BuildSessionOptions { EmitEvents = true, Verbosity = OutputVerbosity.Normal },
            Build(new FakeExecutor(action => Succeed(action, "")), (game, graph)));

        exitCode.Should().Be(0);
        var last = console.Lines[^1];
        last.Should().StartWith("@@PB_EVENT@@");
        using var buildResult = JsonDocument.Parse(last["@@PB_EVENT@@".Length..]);
        buildResult.RootElement.GetProperty("eventType").GetString().Should().Be("buildResult");
        buildResult.RootElement.GetProperty("result").GetProperty("success").GetBoolean().Should().BeTrue();
        buildResult.RootElement.GetProperty("result").GetProperty("counts").GetProperty("totalActions").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_Quiet_PrintsOnlyEventsErrorsAndTheSummary()
    {
        var game = new GameTarget(_context);
        var graph = Graph("Game", ("Compile A.cpp", ActionType.Compile));
        var executor = new FakeExecutor(action => Fail(action, 2, @"C:\src\A.cpp(1): error C2065: 'y': undeclared identifier"));
        using var console = new CapturedConsole();

        var exitCode = await BuildSession.RunAsync(
            new BuildSessionOptions { Verbosity = OutputVerbosity.Quiet },
            async () =>
            {
                Console.WriteLine("Compiling A.cpp");
                AnsiConsole.MarkupLine("[blue]Building Game[/]");
                Console.WriteLine("@@PB_EVENT@@{\"eventType\":\"actionStarted\"}");
                return await Build(executor, (game, graph))();
            });

        exitCode.Should().Be(1);
        console.Lines.Should().Equal(
            "@@PB_EVENT@@{\"eventType\":\"actionStarted\"}",
            @"C:\src\A.cpp(1): error C2065: 'y': undeclared identifier",
            console.Lines[^1]);
        console.Lines[^1].Should().StartWith("BUILD FAILED: Game - 1 action(s), 0 executed, 0 up to date, 1 failed, 1 error(s), 0 warning(s)");
        Console.Out.Should().NotBeOfType<PrefixLineFilterWriter>("the session restores the console");
    }

    [Fact]
    public async Task RunAsync_Verbose_PrintsTheCommandLineOfEachAction()
    {
        var game = new GameTarget(_context);
        var graph = Graph("Game", ("Compile A.cpp", ActionType.Compile));
        using var console = new CapturedConsole();

        await BuildSession.RunAsync(
            new BuildSessionOptions { Verbosity = OutputVerbosity.Verbose },
            Build(new FakeExecutor(action => Succeed(action, "")), (game, graph)));

        console.Lines.Should().Contain("cl /c Compile A.cpp");
    }

    [Fact]
    public async Task RunAsync_UnwritableResultPath_FailsTheBuild()
    {
        var blocker = Path.Combine(_root, "file");
        File.WriteAllText(blocker, "");
        var game = new GameTarget(_context);
        using var console = new CapturedConsole();

        var exitCode = await BuildSession.RunAsync(
            new BuildSessionOptions { ResultJsonPath = Path.Combine(blocker, "result.json"), Verbosity = OutputVerbosity.Normal },
            Build(new FakeExecutor(action => Succeed(action, "")), (game, Graph("Game", ("Compile A.cpp", ActionType.Compile)))));

        exitCode.Should().Be(1);
        console.Text.Should().Contain("Could not write the build result");
    }

    [Fact]
    public async Task RunAsync_BuildThrows_WritesTheResultAndRethrows()
    {
        var resultPath = Path.Combine(_root, "result.json");
        using var console = new CapturedConsole();

        var act = () => BuildSession.RunAsync(
            new BuildSessionOptions { ResultJsonPath = resultPath, Verbosity = OutputVerbosity.Normal },
            () => throw new InvalidOperationException("Rule failure."));

        await act.Should().ThrowAsync<InvalidOperationException>();
        using var result = JsonDocument.Parse(File.ReadAllText(resultPath));
        var error = result.RootElement.GetProperty("errors").EnumerateArray().Single();
        error.GetProperty("code").GetString().Should().Be("PB1006");
        error.GetProperty("message").GetString().Should().Be("Rule failure.");
        BuildSession.Current.Should().BeNull("the session belongs to the flow that started it");
    }

    [Fact]
    public async Task TrackTargetAsync_WithoutSession_JustBuilds()
    {
        var game = new GameTarget(_context);
        var executor = new FakeExecutor(action => Succeed(action, ""));

        BuildSession.Attach(executor, [game], _context).Should().BeSameAs(executor);
        (await BuildSession.TrackTargetAsync(game, () => Task.FromResult(7))).Should().Be(7);
    }

    [Fact]
    public void PrefixLineFilterWriter_PassesOnlyPrefixedLines()
    {
        var inner = new StringWriter { NewLine = "\n" };
        var writer = new PrefixLineFilterWriter(inner, "@@PB_EVENT@@");

        writer.Write("Compiling ");
        writer.WriteLine("Main.cpp");
        writer.Write("@@PB_EVENT@@{\"a\":");
        writer.Write("1}\r\nnoise\n");
        writer.WriteLine("@@PB_EVENT@@{}");

        inner.ToString().Should().Be("@@PB_EVENT@@{\"a\":1}\n@@PB_EVENT@@{}\n");
    }

    private Func<Task<int>> Build(IExecutor executor, params (TargetRules Target, ActionGraph Graph)[] targets) => async () =>
    {
        var attached = BuildSession.Attach(executor, targets.Select(target => target.Target).ToList(), _context);
        var exitCode = 0;
        foreach (var (target, graph) in targets)
        {
            var targetExitCode = await BuildSession.TrackTargetAsync(target, async () => (await attached.ExecuteAsync(graph)).Success ? 0 : 1);
            exitCode = Math.Max(exitCode, targetExitCode);
        }

        return exitCode;
    };

    private ActionGraph Graph(string target, params (string Description, ActionType Type)[] actions)
    {
        var graph = new ActionGraph();
        var index = 0;
        foreach (var (description, type) in actions)
        {
            var output = description.Split(' ')[^1];
            graph.AddAction(new BuildAction
            {
                Id = $"{target}:action_{++index:D6}",
                Type = type,
                Description = description,
                CommandLine = $"cl /c {description}",
                WorkingDirectory = _root,
                Outputs = [new FileItem { Path = Path.Combine(_root, "Binaries", type == ActionType.Compile ? output + ".obj" : output) }]
            });
        }

        return graph;
    }

    private static ActionResult Succeed(BuildAction action, string output) => new()
    {
        Action = action,
        Success = true,
        ExitCode = 0,
        Duration = TimeSpan.FromMilliseconds(5),
        StandardOutput = output
    };

    private static ActionResult Fail(BuildAction action, int exitCode, string output) => new()
    {
        Action = action,
        Success = false,
        ExitCode = exitCode,
        Duration = TimeSpan.FromMilliseconds(5),
        StandardOutput = output
    };

    private sealed class GameTarget(BuildContext context) : TargetRules(context);

    private sealed class CoreTarget(BuildContext context) : TargetRules(context);

    private sealed class FakeExecutor(Func<BuildAction, ActionResult> run) : IExecutor
    {
        public int Calls { get; private set; }

        public string Name => "fake";

        public int MaxParallelism => 1;

        public Task<BuildResult> ExecuteAsync(ActionGraph graph, IProgress<BuildProgress>? progress = null, CancellationToken ct = default)
        {
            Calls++;
            var results = new List<ActionResult>();
            foreach (var action in graph.GetTopologicalOrder())
            {
                progress?.Report(new BuildProgress
                {
                    CompletedActions = results.Count,
                    TotalActions = graph.Count,
                    ActiveActions = 1,
                    CurrentAction = action,
                    LastResult = null
                });
                var result = run(action);
                action.Status = result.Success ? ActionStatus.Completed : ActionStatus.Failed;
                results.Add(result);
                progress?.Report(new BuildProgress
                {
                    CompletedActions = results.Count,
                    TotalActions = graph.Count,
                    ActiveActions = 0,
                    CurrentAction = action,
                    LastResult = result
                });
            }

            return Task.FromResult(new BuildResult
            {
                Success = results.All(result => result.Success),
                TotalDuration = TimeSpan.FromMilliseconds(5 * results.Count),
                TotalActions = graph.Count,
                SuccessfulActions = results.Count(result => result.Success),
                FailedActions = results.Count(result => !result.Success),
                SkippedActions = 0,
                CachedActions = 0,
                ActionResults = results
            });
        }
    }
}
