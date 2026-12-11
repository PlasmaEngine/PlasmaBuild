// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Executors;

/// <summary>
/// Executes build actions locally in parallel.
/// </summary>
public sealed class ParallelExecutor : IExecutor
{
    private readonly int _maxParallelism;
    private readonly SemaphoreSlim _workerSemaphore;
    private readonly ExecutionOptions _execution;

    public string Name => "Parallel Executor";
    public int MaxParallelism => _maxParallelism;

    public ParallelExecutor(int? maxParallelism = null, ExecutionOptions? execution = null)
    {
        _maxParallelism = maxParallelism ?? Environment.ProcessorCount;
        ArgumentOutOfRangeException.ThrowIfLessThan(_maxParallelism, 1);
        _workerSemaphore = new SemaphoreSlim(_maxParallelism);
        _execution = execution ?? new ExecutionOptions();
    }

    public Task<BuildResult> ExecuteAsync(
        ActionGraph graph,
        IProgress<BuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        // One process budget across all concurrently executing target graphs.
        return GraphExecution.RunAsync(graph, new GraphExecution.Settings
        {
            Execute = (action, _, ct) => ExecuteActionAsync(action, ct),
            Slots = _workerSemaphore,
            Durations = _execution.Durations,
            Cache = _execution.Cache,
            KeepGoing = _execution.KeepGoing
        }, progress, ct);
    }

    private static async Task<ActionResult?> ExecuteActionAsync(BuildAction action, CancellationToken ct)
    {
        return await ProcessRunner.RunActionAsync(action, ct);
    }
}
