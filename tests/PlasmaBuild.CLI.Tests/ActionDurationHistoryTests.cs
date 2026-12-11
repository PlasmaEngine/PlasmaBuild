using System.Collections.Concurrent;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Executors;

namespace PlasmaBuild.CLI.Tests;

public sealed class ActionDurationHistoryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");

    public ActionDurationHistoryTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Estimate_UnknownAction_UsesStaticEstimate()
    {
        var history = new ActionDurationHistory(Path.Combine(_directory, "durations.json"), _directory);

        history.Estimate(Compile("a.cpp", TimeSpan.FromSeconds(7))).Should().Be(TimeSpan.FromSeconds(7));
    }

    [Fact]
    public void Save_ThenReload_RestoresBlendedDurations()
    {
        var path = Path.Combine(_directory, "Intermediate", "durations.json");
        var history = new ActionDurationHistory(path, _directory);
        history.Record(Compile("a.cpp"), TimeSpan.FromSeconds(10));
        history.Record(Compile("a.cpp"), TimeSpan.FromSeconds(20));
        history.Save();

        var reloaded = new ActionDurationHistory(path, _directory);

        reloaded.Estimate(Compile("a.cpp")).Should().Be(TimeSpan.FromSeconds(15));
        reloaded.Count.Should().Be(1);
    }

    [Fact]
    public void Estimate_IdentifiesActionsByOutputRelativeToProjectRoot()
    {
        var history = new ActionDurationHistory(Path.Combine(_directory, "durations.json"), _directory);
        history.Record(Compile("a.cpp", id: "Target:action_000001"), TimeSpan.FromSeconds(3));

        history.Estimate(Compile("a.cpp", id: "Target:action_000042")).Should().Be(TimeSpan.FromSeconds(3));
        history.Estimate(Compile("b.cpp")).Should().Be(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Constructor_CorruptFile_StartsEmpty()
    {
        var path = Path.Combine(_directory, "durations.json");
        File.WriteAllText(path, "{ not json");

        new ActionDurationHistory(path, _directory).Count.Should().Be(0);
    }

    [Fact]
    public async Task ExecuteAsync_LearnedDurations_StartSlowestChainFirstAndAreRecorded()
    {
        var path = Path.Combine(_directory, "durations.json");
        var learned = new ActionDurationHistory(path, _directory);
        learned.Record(Compile("slow.cpp"), TimeSpan.FromMinutes(1));
        learned.Record(Compile("fast.cpp"), TimeSpan.FromMilliseconds(1));
        learned.Save();

        var order = new ConcurrentQueue<string>();
        var graph = new ActionGraph();
        graph.AddAction(Compile("fast.cpp", id: "a-fast", order: order));
        graph.AddAction(Compile("slow.cpp", id: "b-slow", order: order));
        var history = new ActionDurationHistory(path, _directory);

        var result = await new ParallelExecutor(1, new ExecutionOptions { Durations = history }).ExecuteAsync(graph);

        result.Success.Should().BeTrue();
        order.Should().Equal("b-slow", "a-fast");
        new ActionDurationHistory(path, _directory).Estimate(Compile("slow.cpp"))
            .Should().BeLessThan(TimeSpan.FromMinutes(1), "the measured duration is blended into the history");
    }

    private BuildAction Compile(
        string source,
        TimeSpan? estimate = null,
        string? id = null,
        ConcurrentQueue<string>? order = null) => new()
    {
        Id = id ?? source,
        Type = ActionType.Compile,
        Description = source,
        CommandLine = source,
        WorkingDirectory = _directory,
        Outputs = [new FileItem { Path = Path.Combine(_directory, "Intermediate", source + ".obj") }],
        EstimatedDuration = estimate ?? TimeSpan.FromSeconds(5),
        ManagedAction = order == null
            ? null
            : (_, _) =>
            {
                order.Enqueue(id ?? source);
                return Task.FromResult(PlasmaBuild.Core.Rules.BuildStepResult.Succeeded());
            }
    };
}
