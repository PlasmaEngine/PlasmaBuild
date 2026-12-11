using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Executors;

namespace PlasmaBuild.CLI.Tests;

public sealed class TargetSchedulerTests
{
    [Fact]
    public async Task ExecuteAsync_IndependentTargetsOverlapAndDependentWaitsForBoth()
    {
        var (root, targets) = Targets();
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var finished = 0;
        var rootStarted = false;
        var execution = TargetScheduler.ExecuteAsync(root, targets, 2, async target =>
        {
            if (target == root)
            {
                finished.Should().Be(2);
                rootStarted = true;
                return true;
            }
            if (Interlocked.Increment(ref started) == 2) bothStarted.TrySetResult();
            await release.Task;
            Interlocked.Increment(ref finished);
            return true;
        });
        try
        {
            await bothStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            rootStarted.Should().BeFalse();
        }
        finally { release.TrySetResult(); }
        (await execution).Should().BeTrue();
        rootStarted.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteAsync_FailureDrainsRunningWorkAndNeverBuildsDependent()
    {
        var (root, targets) = Targets();
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dependentStarted = false;
        var execution = TargetScheduler.ExecuteAsync(root, targets, 2, async target =>
        {
            if (target == root) { dependentStarted = true; return true; }
            if (target.Name == "First")
            {
                await secondStarted.Task;
                firstFailed.TrySetResult();
                return false;
            }
            secondStarted.TrySetResult();
            await releaseSecond.Task;
            return true;
        });
        try
        {
            await firstFailed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            execution.IsCompleted.Should().BeFalse();
        }
        finally { releaseSecond.TrySetResult(); }
        (await execution).Should().BeFalse();
        dependentStarted.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_TargetsWithSharedDeclaredOutputAreSerialized()
    {
        var (root, targets) = Targets();
        var active = 0;
        var maximum = 0;
        (await TargetScheduler.ExecuteAsync(root, targets, 3, async _ =>
        {
            var count = Interlocked.Increment(ref active);
            maximum = Math.Max(maximum, count);
            await Task.Yield();
            Interlocked.Decrement(ref active);
            return true;
        }, _ => ["shared-output"])).Should().BeTrue();
        maximum.Should().Be(1);
    }

    [Fact]
    public async Task ParallelExecutor_ConcurrentGraphsShareOneWorkerLimit()
    {
        await AssertWorkerLimitAsync(new ParallelExecutor(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_AfterFailure_KeepGoingBuildsIndependentTargetsOnly(bool keepGoing)
    {
        var (root, targets) = Targets();
        var built = new List<string>();

        var success = await TargetScheduler.ExecuteAsync(root, targets, 1, target =>
        {
            built.Add(target.Name);
            return Task.FromResult(target.Name != "First");
        }, keepGoing: keepGoing);

        success.Should().BeFalse();
        built.Should().Contain("First").And.NotContain(root.Name);
        built.Contains("Second").Should().Be(keepGoing);
    }

    internal static async Task AssertWorkerLimitAsync(IExecutor executor)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var twoStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var graphs = Enumerable.Range(0, 4).Select(index =>
        {
            var graph = new ActionGraph();
            graph.AddAction(new BuildAction
            {
                Id = $"action-{index}", Type = ActionType.Custom, Description = "wait", CommandLine = "",
                WorkingDirectory = Environment.CurrentDirectory,
                ManagedAction = async (_, _) =>
                {
                    if (Interlocked.Increment(ref started) == 2) twoStarted.TrySetResult();
                    await release.Task;
                    return BuildStepResult.Succeeded();
                }
            });
            return graph;
        }).ToArray();
        var execution = Task.WhenAll(graphs.Select(graph => executor.ExecuteAsync(graph)));
        try
        {
            await twoStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(100);
            Volatile.Read(ref started).Should().Be(2, "concurrent targets must not each allocate a full worker pool");
        }
        finally { release.TrySetResult(); }
        (await execution).Should().OnlyContain(result => result.Success);
        started.Should().Be(4);
    }

    private static (TargetRules Root, IReadOnlyList<TargetRules> All) Targets()
    {
        var context = new BuildContext
        {
            Platform = TargetPlatform.Windows, Architecture = TargetArchitecture.X64, Configuration = BuildConfiguration.Development,
            ProjectRoot = Environment.CurrentDirectory, IntermediateDirectory = "Intermediate", OutputDirectory = "Binaries"
        };
        var root = new RootTarget(context);
        root.TargetDependencies.Add("First");
        root.TargetDependencies.Add("Second");
        return (root, [root, new FirstTarget(context), new SecondTarget(context)]);
    }

    private sealed class RootTarget(BuildContext context) : TargetRules(context);
    private sealed class FirstTarget(BuildContext context) : TargetRules(context);
    private sealed class SecondTarget(BuildContext context) : TargetRules(context);
}
