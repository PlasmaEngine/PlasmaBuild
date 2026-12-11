using PlasmaBuild.Executors;

namespace PlasmaBuild.CLI.Tests;

public sealed class ProcessRunnerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");

    public ProcessRunnerTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task RunAsync_ShellCommandWithQuotesAndBackslashes_ReachesShellUnchanged()
    {
        var output = Path.Combine(_directory, "out.txt");
        var command = OperatingSystem.IsWindows()
            ? $"echo \"a & b\"> \"{output}\""
            : $"printf '%s|%s' \"a\\\"b\" 'c\\d' > \"{output}\"";

        var result = await ProcessRunner.RunAsync(ProcessRunner.CreateShellLaunch(command, _directory));

        result.ExitCode.Should().Be(0, result.StandardError);
        File.ReadAllText(output).TrimEnd().Should().Be(OperatingSystem.IsWindows() ? "\"a & b\"" : "a\"b|c\\d");
    }

    [Fact]
    public async Task RunAsync_ShellCommand_KeepsShellExpansionOfTheCommand()
    {
        var output = Path.Combine(_directory, "out.txt");
        var command = OperatingSystem.IsWindows()
            ? $"set PB_VALUE=expanded&& call echo %PB_VALUE%> \"{output}\""
            : $"PB_VALUE=expanded; printf '%s' \"$PB_VALUE\" > \"{output}\"";

        var result = await ProcessRunner.RunAsync(ProcessRunner.CreateShellLaunch(command, _directory));

        result.ExitCode.Should().Be(0, result.StandardError);
        File.ReadAllText(output).TrimEnd().Should().Be("expanded");
    }

    [Fact]
    public async Task RunAsync_Cancelled_KillsTheProcessTreeBeforeItFinishes()
    {
        var marker = Path.Combine(_directory, "finished.txt");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var run = () => ProcessRunner.RunAsync(
            ProcessRunner.CreateShellLaunch(SlowCommandWritingMarker(marker), _directory), cancellation.Token);

        await run.Should().ThrowAsync<OperationCanceledException>();
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
        await Task.Delay(TimeSpan.FromSeconds(3));
        File.Exists(marker).Should().BeFalse("the cancelled command must not keep running");
    }

    [Fact]
    public async Task CancellableExecutor_BuildCancellation_StopsGraphsStartedWithoutAToken()
    {
        var marker = Path.Combine(_directory, "finished.txt");
        var graph = new PlasmaBuild.Core.Graph.ActionGraph();
        graph.AddAction(new PlasmaBuild.Core.Graph.BuildAction
        {
            Id = "slow",
            Type = PlasmaBuild.Core.Graph.ActionType.Custom,
            Description = "slow",
            CommandLine = SlowCommandWritingMarker(marker),
            WorkingDirectory = _directory
        });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var executor = new CancellableExecutor(new ParallelExecutor(1), cancellation.Token);

        var run = () => executor.ExecuteAsync(graph);

        await run.Should().ThrowAsync<OperationCanceledException>();
        await Task.Delay(TimeSpan.FromSeconds(3));
        File.Exists(marker).Should().BeFalse("cancelling the build must kill running actions");
    }

    [Fact]
    public async Task RunAsync_CapturesExitCodeAndOutputStreams()
    {
        var command = OperatingSystem.IsWindows()
            ? "echo out& echo err 1>&2& exit 7"
            : "echo out; echo err 1>&2; exit 7";

        var result = await ProcessRunner.RunAsync(ProcessRunner.CreateShellLaunch(command, _directory));

        result.ExitCode.Should().Be(7);
        result.StandardOutput.Trim().Should().Be("out");
        result.StandardError.Trim().Should().Be("err");
    }

    // Takes about two seconds, then writes the marker.
    private static string SlowCommandWritingMarker(string marker) => OperatingSystem.IsWindows()
        ? $"ping -n 3 127.0.0.1 > nul && echo done> \"{marker}\""
        : $"sleep 2 && echo done > \"{marker}\"";
}
