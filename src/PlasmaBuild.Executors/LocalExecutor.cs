// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Executors;

/// <summary>
/// Single-threaded local executor for debugging and simple builds.
/// </summary>
public sealed class LocalExecutor : IExecutor
{
    public string Name => "Local Executor";
    public int MaxParallelism => 1;
    
    public async Task<BuildResult> ExecuteAsync(
        ActionGraph graph,
        IProgress<BuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        // Use parallel executor with parallelism of 1
        var parallelExecutor = new ParallelExecutor(maxParallelism: 1);
        return await parallelExecutor.ExecuteAsync(graph, progress, ct);
    }
}
