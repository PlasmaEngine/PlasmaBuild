// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Distributed;

namespace PlasmaBuild.Executors;

/// <summary>
/// Hybrid executor that distributes work between local and remote execution.
/// Uses dynamic execution to race local vs remote for optimal latency.
/// </summary>
public sealed class HybridExecutor : IExecutor
{
    private readonly int _localParallelism;
    private readonly IPlasmaBuildCoordinator _coordinator;
    private readonly ExecutionOptions _execution;
    private readonly HybridExecutorOptions _options;
    private readonly SemaphoreSlim _localSemaphore;
    private readonly SemaphoreSlim _remoteSemaphore;
    
    public string Name => "Hybrid Executor";
    public int MaxParallelism => _localParallelism + _options.MaxRemoteActions;
    
    public HybridExecutor(
        IPlasmaBuildCoordinator coordinator,
        HybridExecutorOptions? options = null,
        ExecutionOptions? execution = null)
    {
        _coordinator = coordinator;
        _options = options ?? new HybridExecutorOptions();
        _localParallelism = _options.LocalParallelism ?? Math.Max(1, Environment.ProcessorCount / 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(_localParallelism, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaxRemoteActions, 1);
        _localSemaphore = new SemaphoreSlim(_localParallelism);
        _remoteSemaphore = new SemaphoreSlim(_options.MaxRemoteActions);
        _execution = execution ?? new ExecutionOptions();
    }
    
    public async Task<BuildResult> ExecuteAsync(
        ActionGraph graph,
        IProgress<BuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        graph.ComputePriorities();

        // Check coordinator availability
        var coordinatorStatus = await TryGetCoordinatorStatusAsync(ct);
        var useRemote = coordinatorStatus != null && coordinatorStatus.ActiveAgents > 0;

        return await GraphExecution.RunAsync(graph, new GraphExecution.Settings
        {
            Execute = (action, gate, token) => ExecuteActionAsync(action, useRemote, gate, token),
            Durations = _execution.Durations,
            Cache = _execution.Cache,
            KeepGoing = _execution.KeepGoing
        }, progress, ct);
    }

    private Task<ActionResult?> ExecuteActionAsync(
        BuildAction action,
        bool useRemote,
        GraphExecution.ExecutionGate gate,
        CancellationToken ct)
    {
        // Decide: local or remote?
        var executeRemotely = useRemote &&
                              action.ManagedAction == null &&
                              (_options.RouteAllProcessActionsToCoordinator ||
                               (_options.PreferRemoteForCompilation &&
                                action.CanExecuteRemotely &&
                                action.Type == ActionType.Compile));

        if (executeRemotely && _options.UseDynamicExecution)
        {
            // Race local vs remote
            return ExecuteWithRaceAsync(action, gate, ct);
        }

        return executeRemotely
            ? ExecuteRemoteAsync(action, gate, ct)
            : ExecuteLocalAsync(action, gate, ct);
    }
    
    private async Task<ActionResult?> ExecuteWithRaceAsync(
        BuildAction action,
        GraphExecution.ExecutionGate gate,
        CancellationToken ct)
    {
        using var localCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var remoteCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        
        var localTask = ExecuteLocalAsync(action, gate, localCts.Token);
        var remoteTask = ExecuteRemoteAsync(action, gate, remoteCts.Token);
        
        var completedTask = await Task.WhenAny(localTask, remoteTask);

        // Cancel the slower execution
        var slowerTask = completedTask == localTask ? remoteTask : localTask;
        await (completedTask == localTask ? remoteCts : localCts).CancelAsync();

        // Wait for the loser to stop (a local process is killed) so it cannot overwrite the winner's outputs.
        try
        {
            await slowerTask;
        }
        catch (Exception)
        {
            // The loser's outcome is irrelevant once the winner has a result.
        }

        return await completedTask;
    }
    
    private async Task<ActionResult?> ExecuteLocalAsync(
        BuildAction action,
        GraphExecution.ExecutionGate gate,
        CancellationToken ct)
    {
        await _localSemaphore.WaitAsync(ct);
        
        try
        {
            // Actions queue for this executor's own slots, so one may reach the front after a failure.
            if (!gate.IsOpen)
                return null;

            var result = await ProcessRunner.RunActionAsync(action, ct);
            if (!ct.IsCancellationRequested)
                gate.Observe(result);
            return result;
        }
        finally
        {
            _localSemaphore.Release();
        }
    }
    
    private async Task<ActionResult?> ExecuteRemoteAsync(
        BuildAction action,
        GraphExecution.ExecutionGate gate,
        CancellationToken ct)
    {
        await _remoteSemaphore.WaitAsync(ct);
        
        try
        {
            if (!gate.IsOpen)
                return null;

            var stopwatch = Stopwatch.StartNew();

            // Coordinator results are keyed by the action digest, which covers headers only through the compile state
            // input; while that state is unknown (ForceOutOfDate) the digest is incomplete. The build cache, which
            // keys headers separately, is consulted before this regardless of freshness.
            if (_execution.UseCoordinatorCache &&
                action.ActionDigest.HasValue &&
                action.Outputs.Count > 0 &&
                !action.Inputs.Any(input => input.ForceOutOfDate))
            {
                var cached = await _coordinator.GetCachedResultAsync(
                    action.ActionDigest.Value,
                    action.Outputs.Select(output => output.Path).ToList(),
                    ct);
                if (cached is { Success: true })
                {
                    stopwatch.Stop();
                    return new ActionResult
                    {
                        Action = action,
                        Success = true,
                        Duration = stopwatch.Elapsed,
                        StandardOutput = cached.StandardOutput,
                        StandardError = cached.StandardError,
                        ExitCode = cached.ExitCode,
                        WasCached = true,
                        WasRemote = true,
                        RemoteAgentId = cached.Metadata?.WorkerId ?? "coordinator-cache"
                    };
                }
            }
            
            // Submit to coordinator
            var handle = await _coordinator.ExecuteAsync(action, ct);
            
            // Wait for completion
            var remoteResult = await _coordinator.WaitForCompletionAsync(handle, ct);
            
            stopwatch.Stop();
            
            // Download outputs
            if (remoteResult.Success)
            {
                // In a full implementation, we'd download outputs from CAS here
            }
            
            var result = new ActionResult
            {
                Action = action,
                Success = remoteResult.Success || action.ContinueOnError,
                Duration = stopwatch.Elapsed,
                StandardOutput = remoteResult.StandardOutput,
                StandardError = remoteResult.StandardError,
                ExitCode = remoteResult.ExitCode,
                WasCached = false,
                WasRemote = true,
                RemoteAgentId = remoteResult.Metadata?.WorkerId
            };
            if (!ct.IsCancellationRequested)
                gate.Observe(result);
            return result;
        }
        finally
        {
            _remoteSemaphore.Release();
        }
    }
    
    private async Task<CoordinatorStatus?> TryGetCoordinatorStatusAsync(CancellationToken ct)
    {
        try
        {
            return await _coordinator.GetStatusAsync(ct);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// Options for the hybrid executor.
/// </summary>
public sealed class HybridExecutorOptions
{
    /// <summary>
    /// Maximum local parallel actions. Defaults to half of processor count.
    /// </summary>
    public int? LocalParallelism { get; init; }
    
    /// <summary>
    /// Maximum concurrent remote actions.
    /// </summary>
    public int MaxRemoteActions { get; init; } = 100;
    
    /// <summary>
    /// Whether to race local vs remote execution.
    /// </summary>
    public bool UseDynamicExecution { get; init; } = false;
    
    /// <summary>
    /// Prefer remote execution for compilation.
    /// </summary>
    public bool PreferRemoteForCompilation { get; init; } = true;

    /// <summary>
    /// Routes every shell/process action through the coordinator, including PCH,
    /// link, archive, copy, and custom command actions. Managed in-process actions
    /// remain local because they cannot be serialized.
    /// </summary>
    public bool RouteAllProcessActionsToCoordinator { get; init; } = false;
}
