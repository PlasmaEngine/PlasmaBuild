using System.Collections.Concurrent;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Executors;

namespace PlasmaBuild.CLI.Tests;

public sealed class ExecutorSchedulingTests
{
    [Fact]
    public async Task ExecuteAsync_SingleWorker_StartsReadyActionsInPriorityOrder()
    {
        var order = new ConcurrentQueue<string>();
        var graph = new ActionGraph();
        graph.AddAction(Managed("low", order, priority: 10));
        graph.AddAction(Managed("high", order, priority: -5));
        graph.AddAction(Managed("middle", order, priority: 0));

        var result = await new ParallelExecutor(1).ExecuteAsync(graph);

        result.Success.Should().BeTrue();
        order.Should().Equal("high", "middle", "low");
    }

    [Fact]
    public async Task ExecuteAsync_ManyActions_RunEachOnceAfterItsDependencies()
    {
        var order = new ConcurrentQueue<string>();
        var graph = new ActionGraph();
        const int width = 300;
        graph.AddAction(Managed("root", order));
        for (var index = 0; index < width; index++)
        {
            graph.AddAction(Managed($"leaf-{index}", order));
            graph.AddDependency($"leaf-{index}", "root");
        }
        graph.AddAction(Managed("sink", order));
        for (var index = 0; index < width; index++)
            graph.AddDependency("sink", $"leaf-{index}");

        var result = await new ParallelExecutor(8).ExecuteAsync(graph);

        result.Success.Should().BeTrue();
        result.SuccessfulActions.Should().Be(width + 2);
        order.Should().HaveCount(width + 2).And.OnlyHaveUniqueItems();
        order.First().Should().Be("root");
        order.Last().Should().Be("sink");
        graph.Actions.Should().OnlyContain(action => action.Status == ActionStatus.Completed);
    }

    [Fact]
    public async Task ExecuteAsync_FailedAction_NeverStartsItsDependants()
    {
        var order = new ConcurrentQueue<string>();
        var graph = new ActionGraph();
        graph.AddAction(Managed("fails", order, succeed: false));
        graph.AddAction(Managed("dependant", order));
        graph.AddDependency("dependant", "fails");

        var result = await new ParallelExecutor(2).ExecuteAsync(graph);

        result.Success.Should().BeFalse();
        result.FailedActions.Should().Be(1);
        order.Should().Equal("fails");
        graph.GetAction("dependant")!.Status.Should().Be(ActionStatus.Failed);
    }

    [Fact]
    public async Task ExecuteAsync_AfterFailure_StopsStartingNewActionsByDefault()
    {
        var order = new ConcurrentQueue<string>();
        var graph = new ActionGraph();
        graph.AddAction(Managed("fails", order, priority: -10, succeed: false));
        graph.AddAction(Managed("independent", order));

        var result = await new ParallelExecutor(1).ExecuteAsync(graph);

        result.Success.Should().BeFalse();
        order.Should().Equal("fails");
        graph.GetAction("independent")!.Status.Should().Be(ActionStatus.Pending);
    }

    [Fact]
    public async Task ExecuteAsync_KeepGoing_RunsEveryActionThatDoesNotDependOnAFailure()
    {
        var order = new ConcurrentQueue<string>();
        var graph = new ActionGraph();
        graph.AddAction(Managed("fails", order, priority: -10, succeed: false));
        graph.AddAction(Managed("blocked", order));
        graph.AddAction(Managed("independent", order));
        graph.AddAction(Managed("also-fails", order, succeed: false));
        graph.AddDependency("blocked", "fails");

        var result = await new ParallelExecutor(1, new ExecutionOptions { KeepGoing = true }).ExecuteAsync(graph);

        result.Success.Should().BeFalse();
        result.FailedActions.Should().Be(2);
        result.SuccessfulActions.Should().Be(1);
        order.Should().BeEquivalentTo(["fails", "independent", "also-fails"]);
        graph.GetAction("blocked")!.Status.Should().Be(ActionStatus.Failed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HybridExecutor_AfterFailure_StartsQueuedActionsOnlyWhenKeepingGoing(bool keepGoing)
    {
        // Every action is handed to the executor at once and queues for its single local slot, in any order.
        var order = new ConcurrentQueue<string>();
        var graph = new ActionGraph();
        graph.AddAction(Managed("fails", order, succeed: false));
        graph.AddAction(Managed("first", order));
        graph.AddAction(Managed("second", order));
        var executor = new HybridExecutor(
            new UnavailableCoordinator(),
            new HybridExecutorOptions { LocalParallelism = 1 },
            new ExecutionOptions { KeepGoing = keepGoing });

        var result = await executor.ExecuteAsync(graph);

        result.Success.Should().BeFalse();
        result.ActionResults.Should().HaveCount(order.Count);
        if (keepGoing)
            order.Should().HaveCount(3);
        else
            order.Last().Should().Be("fails", "no queued action may start once a failure has been seen");
    }

    internal static BuildAction Managed(
        string id,
        ConcurrentQueue<string> order,
        int priority = 0,
        bool succeed = true,
        Func<Task>? body = null) => new()
    {
        Id = id,
        Type = ActionType.Custom,
        Description = id,
        CommandLine = id,
        WorkingDirectory = Path.GetTempPath(),
        Priority = priority,
        ManagedAction = async (_, _) =>
        {
            order.Enqueue(id);
            if (body != null)
                await body();
            return succeed ? BuildStepResult.Succeeded() : BuildStepResult.Failed($"{id} failed");
        }
    };

    private sealed class UnavailableCoordinator : PlasmaBuild.Distributed.IPlasmaBuildCoordinator
    {
        public event EventHandler<PlasmaBuild.Distributed.OperationStatusChangedEventArgs>? OperationStatusChanged
        {
            add { }
            remove { }
        }

        public Task<PlasmaBuild.Distributed.OperationHandle> ExecuteAsync(BuildAction action, CancellationToken ct = default) =>
            throw new InvalidOperationException("No coordinator.");

        public Task<PlasmaBuild.Distributed.RemoteActionResult> WaitForCompletionAsync(
            PlasmaBuild.Distributed.OperationHandle handle, CancellationToken ct = default) =>
            throw new InvalidOperationException("No coordinator.");

        public Task<PlasmaBuild.Distributed.RemoteActionResult?> GetCachedResultAsync(
            PlasmaBuild.Core.Interfaces.ContentDigest actionDigest,
            IReadOnlyList<string>? expectedOutputs = null,
            CancellationToken ct = default) => Task.FromResult<PlasmaBuild.Distributed.RemoteActionResult?>(null);

        public Task<PlasmaBuild.Distributed.CoordinatorStatus> GetStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(new PlasmaBuild.Distributed.CoordinatorStatus());
    }
}
