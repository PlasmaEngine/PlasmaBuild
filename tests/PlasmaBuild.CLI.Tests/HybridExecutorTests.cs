using FluentAssertions;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Distributed;
using PlasmaBuild.Executors;

namespace PlasmaBuild.CLI.Tests;

public sealed class HybridExecutorTests
{
    [Fact]
    public async Task ExecuteAsync_ConcurrentGraphsShareLocalWorkerLimit()
    {
        await TargetSchedulerTests.AssertWorkerLimitAsync(new HybridExecutor(new RecordingCoordinator(),
            new HybridExecutorOptions { LocalParallelism = 2, MaxRemoteActions = 2 }));
    }

    [Fact]
    public async Task ExecuteAsync_RouteAllProcessActions_SendsPchCompileAndLinkToCoordinator()
    {
        var coordinator = new RecordingCoordinator();
        var graph = new ActionGraph();
        graph.AddAction(CreateAction("pch", ActionType.GeneratePCH, canExecuteRemotely: false));
        graph.AddAction(CreateAction("compile", ActionType.Compile, canExecuteRemotely: false));
        graph.AddAction(CreateAction("link", ActionType.Link, canExecuteRemotely: false));
        graph.AddDependency("compile", "pch");
        graph.AddDependency("link", "compile");
        var executor = new HybridExecutor(coordinator, new HybridExecutorOptions
        {
            LocalParallelism = 1,
            MaxRemoteActions = 1,
            RouteAllProcessActionsToCoordinator = true
        });

        var result = await executor.ExecuteAsync(graph);

        result.Success.Should().BeTrue();
        coordinator.ExecutedActions.Select(action => action.Type)
            .Should().Equal(ActionType.GeneratePCH, ActionType.Compile, ActionType.Link);
        result.ActionResults.Should().OnlyContain(action => action.WasRemote);
        result.ActionResults.Should().OnlyContain(action => action.RemoteAgentId == "local-test-agent");
    }

    [Fact]
    public async Task ExecuteAsync_RouteAllProcessActions_KeepsManagedActionLocal()
    {
        var coordinator = new RecordingCoordinator();
        var managedExecuted = false;
        var action = new BuildAction
        {
            Id = "managed",
            Type = ActionType.Custom,
            Description = "managed",
            CommandLine = "managed",
            WorkingDirectory = Environment.CurrentDirectory,
            CanExecuteRemotely = false,
            ManagedAction = (_, _) =>
            {
                managedExecuted = true;
                return Task.FromResult(BuildStepResult.Succeeded());
            }
        };
        var graph = new ActionGraph();
        graph.AddAction(action);
        var executor = new HybridExecutor(coordinator, new HybridExecutorOptions
        {
            LocalParallelism = 1,
            MaxRemoteActions = 1,
            RouteAllProcessActionsToCoordinator = true
        });

        var result = await executor.ExecuteAsync(graph);

        result.Success.Should().BeTrue();
        managedExecuted.Should().BeTrue();
        coordinator.ExecutedActions.Should().BeEmpty();
        result.ActionResults.Should().ContainSingle(actionResult => !actionResult.WasRemote);
    }

    [Fact]
    public async Task ExecuteAsync_CoordinatorCacheHit_RestoresWithoutSubmittingOperation()
    {
        var coordinator = new RecordingCoordinator
        {
            CachedResult = new RemoteActionResult
            {
                Success = true,
                ExitCode = 0,
                StandardOutput = "restored",
                Metadata = new RemoteExecutionMetadata { WorkerId = "coordinator-cache" }
            }
        };
        var output = Path.Combine(Path.GetTempPath(), $"plasmabuild-cache-{Guid.NewGuid():N}.obj");
        var action = CreateAction("compile", ActionType.Compile, canExecuteRemotely: true);
        action.ActionDigest = new ContentDigest("cached-digest", 13);
        action = new BuildAction
        {
            Id = action.Id,
            Type = action.Type,
            Description = action.Description,
            CommandLine = action.CommandLine,
            WorkingDirectory = action.WorkingDirectory,
            CanExecuteRemotely = action.CanExecuteRemotely,
            ActionDigest = action.ActionDigest,
            Outputs = [new FileItem { Path = output }]
        };
        var graph = new ActionGraph();
        graph.AddAction(action);
        var executor = new HybridExecutor(coordinator, new HybridExecutorOptions
        {
            LocalParallelism = 1,
            MaxRemoteActions = 1,
            RouteAllProcessActionsToCoordinator = true
        });

        var result = await executor.ExecuteAsync(graph);

        result.Success.Should().BeTrue();
        result.CachedActions.Should().Be(1);
        result.ActionResults.Should().ContainSingle(item => item.WasCached && item.WasRemote);
        coordinator.ExecutedActions.Should().BeEmpty();
        coordinator.CacheLookups.Should().ContainSingle().Which.Should().Be(action.ActionDigest.Value);
        coordinator.ExpectedOutputs.Should().ContainSingle().Which.Should().Be(output);
    }

    [Fact]
    public async Task ExecuteAsync_LocalActionWithContinueOnError_SucceedsDespiteNonZeroExit()
    {
        var action = new BuildAction
        {
            Id = "step",
            Type = ActionType.Custom,
            Description = "step",
            CommandLine = "exit 3",
            WorkingDirectory = Path.GetTempPath(),
            CanExecuteRemotely = false,
            ContinueOnError = true
        };
        var graph = new ActionGraph();
        graph.AddAction(action);
        var executor = new HybridExecutor(new RecordingCoordinator(), new HybridExecutorOptions
        {
            LocalParallelism = 1,
            MaxRemoteActions = 1
        });

        var result = await executor.ExecuteAsync(graph);

        result.Success.Should().BeTrue();
        result.ActionResults.Should().ContainSingle().Which.ExitCode.Should().Be(3);
        action.Status.Should().Be(ActionStatus.Completed);
    }

    [Fact]
    public async Task ExecuteAsync_RemoteActionWithContinueOnError_SucceedsDespiteFailure()
    {
        var coordinator = new RecordingCoordinator { RemoteExitCode = 2 };
        var action = new BuildAction
        {
            Id = "step",
            Type = ActionType.Custom,
            Description = "step",
            CommandLine = "step",
            WorkingDirectory = Environment.CurrentDirectory,
            ContinueOnError = true
        };
        var graph = new ActionGraph();
        graph.AddAction(action);
        var executor = new HybridExecutor(coordinator, new HybridExecutorOptions
        {
            LocalParallelism = 1,
            MaxRemoteActions = 1,
            RouteAllProcessActionsToCoordinator = true
        });

        var result = await executor.ExecuteAsync(graph);

        result.Success.Should().BeTrue();
        coordinator.ExecutedActions.Should().ContainSingle();
        result.ActionResults.Should().ContainSingle().Which.ExitCode.Should().Be(2);
    }

    private static BuildAction CreateAction(string id, ActionType type, bool canExecuteRemotely) => new()
    {
        Id = id,
        Type = type,
        Description = id,
        CommandLine = id,
        WorkingDirectory = Environment.CurrentDirectory,
        CanExecuteRemotely = canExecuteRemotely
    };

    private sealed class RecordingCoordinator : IPlasmaBuildCoordinator
    {
        private readonly Dictionary<string, BuildAction> _operations = [];

        public List<BuildAction> ExecutedActions { get; } = [];
        public List<ContentDigest> CacheLookups { get; } = [];
        public List<string> ExpectedOutputs { get; } = [];
        public RemoteActionResult? CachedResult { get; init; }
        public int RemoteExitCode { get; init; }

        public event EventHandler<OperationStatusChangedEventArgs>? OperationStatusChanged
        {
            add { }
            remove { }
        }

        public Task<OperationHandle> ExecuteAsync(BuildAction action, CancellationToken ct = default)
        {
            ExecutedActions.Add(action);
            var operationName = $"operation-{ExecutedActions.Count}";
            _operations[operationName] = action;
            return Task.FromResult(new OperationHandle
            {
                OperationName = operationName,
                ActionDigest = action.ActionDigest ?? new ContentDigest(action.Id, 0),
                State = OperationState.Queued
            });
        }

        public Task<RemoteActionResult> WaitForCompletionAsync(OperationHandle handle, CancellationToken ct = default)
        {
            _operations.Should().ContainKey(handle.OperationName);
            return Task.FromResult(new RemoteActionResult
            {
                Success = RemoteExitCode == 0,
                ExitCode = RemoteExitCode,
                Metadata = new RemoteExecutionMetadata { WorkerId = "local-test-agent" }
            });
        }

        public Task<RemoteActionResult?> GetCachedResultAsync(
            ContentDigest actionDigest,
            IReadOnlyList<string>? expectedOutputs = null,
            CancellationToken ct = default)
        {
            CacheLookups.Add(actionDigest);
            ExpectedOutputs.AddRange(expectedOutputs ?? []);
            return Task.FromResult(CachedResult);
        }

        public Task<CoordinatorStatus> GetStatusAsync(CancellationToken ct = default) =>
            Task.FromResult(new CoordinatorStatus { RegisteredAgents = 1, ActiveAgents = 1 });
    }
}
