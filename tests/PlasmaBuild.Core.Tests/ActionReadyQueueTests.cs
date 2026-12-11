// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

public class ActionReadyQueueTests
{
    [Fact]
    public void Constructor_OnlyActionsWithoutPendingDependenciesAreReady()
    {
        var (graph, a, b, c) = Diamond();

        var queue = new ActionReadyQueue(graph);

        DequeueAll(queue).Should().Equal(a);
        queue.Remaining.Should().Be(4);
    }

    [Fact]
    public void MarkSucceeded_ReleasesDependantOnlyWhenEveryDependencyFinished()
    {
        var (graph, a, b, c) = Diamond();
        var d = graph.GetAction("d")!;
        var queue = new ActionReadyQueue(graph);
        queue.TryDequeue(out _);

        Succeed(queue, a, ActionStatus.Completed);
        DequeueAll(queue).Should().BeEquivalentTo([b, c]);

        Succeed(queue, b, ActionStatus.Skipped);
        queue.ReadyCount.Should().Be(0);

        Succeed(queue, c, ActionStatus.Cached);
        DequeueAll(queue).Should().Equal(d);
        Succeed(queue, d, ActionStatus.Completed);
        queue.Remaining.Should().Be(0);
    }

    [Fact]
    public void TryDequeue_ReturnsLowestPriorityFirstThenId()
    {
        var graph = new ActionGraph();
        var late = Action("a-late", priority: 5);
        var first = Action("z-first", priority: -10);
        var tieB = Action("b", priority: 0);
        var tieA = Action("a", priority: 0);
        foreach (var action in new[] { late, first, tieB, tieA })
            graph.AddAction(action);

        DequeueAll(new ActionReadyQueue(graph)).Should().Equal(first, tieA, tieB, late);
    }

    [Fact]
    public void MarkFailed_FailsEveryTransitiveDependantAndKeepsIndependentWork()
    {
        var (graph, a, b, c) = Diamond();
        var d = graph.GetAction("d")!;
        var independent = Action("independent");
        graph.AddAction(independent);
        var queue = new ActionReadyQueue(graph);
        DequeueAll(queue);
        Succeed(queue, a, ActionStatus.Completed);
        DequeueAll(queue);

        var blocked = queue.MarkFailed(b);

        blocked.Should().Equal(d);
        b.Status.Should().Be(ActionStatus.Failed);
        d.Status.Should().Be(ActionStatus.Failed);
        c.Status.Should().Be(ActionStatus.Pending);
        independent.Status.Should().Be(ActionStatus.Pending);
        queue.Remaining.Should().Be(2);
    }

    [Fact]
    public void Constructor_DependencyAlreadyFailed_FailsDependantsImmediately()
    {
        var (graph, a, b, c) = Diamond();
        a.Status = ActionStatus.Failed;

        var queue = new ActionReadyQueue(graph);

        queue.ReadyCount.Should().Be(0);
        queue.Remaining.Should().Be(0);
        graph.Actions.Where(action => action != a).Should().OnlyContain(action => action.Status == ActionStatus.Failed);
    }

    [Fact]
    public void Constructor_LongChain_SchedulesInDependencyOrder()
    {
        var graph = new ActionGraph();
        const int length = 5000;
        for (var index = 0; index < length; index++)
        {
            graph.AddAction(Action($"action-{index:D5}"));
            if (index > 0)
                graph.AddDependency($"action-{index:D5}", $"action-{index - 1:D5}");
        }

        var queue = new ActionReadyQueue(graph);
        var order = new List<string>();
        while (queue.TryDequeue(out var action))
        {
            order.Add(action.Id);
            Succeed(queue, action, ActionStatus.Completed);
        }

        order.Should().HaveCount(length);
        order.Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    private static (ActionGraph Graph, BuildAction A, BuildAction B, BuildAction C) Diamond()
    {
        var graph = new ActionGraph();
        var a = Action("a");
        var b = Action("b");
        var c = Action("c");
        var d = Action("d");
        foreach (var action in new[] { a, b, c, d })
            graph.AddAction(action);
        graph.AddDependency("b", "a");
        graph.AddDependency("c", "a");
        graph.AddDependency("d", "b");
        graph.AddDependency("d", "c");
        return (graph, a, b, c);
    }

    private static void Succeed(ActionReadyQueue queue, BuildAction action, ActionStatus status)
    {
        action.Status = status;
        queue.MarkSucceeded(action);
    }

    private static List<BuildAction> DequeueAll(ActionReadyQueue queue)
    {
        var actions = new List<BuildAction>();
        while (queue.TryDequeue(out var action))
            actions.Add(action);
        return actions;
    }

    private static BuildAction Action(string id, int priority = 0) => new()
    {
        Id = id,
        Type = ActionType.Custom,
        Description = id,
        CommandLine = id,
        WorkingDirectory = Path.GetTempPath(),
        Priority = priority
    };
}
