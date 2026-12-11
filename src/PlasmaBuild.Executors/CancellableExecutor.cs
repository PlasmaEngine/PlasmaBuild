// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Executors;

/// <summary>
/// Applies a build-wide cancellation token to every graph an executor runs, so callers that do not pass a
/// token still stop (and kill their tool processes) when the build is cancelled.
/// </summary>
public sealed class CancellableExecutor(IExecutor inner, CancellationToken buildCancellation) : IExecutor
{
    public string Name => inner.Name;
    public int MaxParallelism => inner.MaxParallelism;

    /// <summary>
    /// The wrapped executor.
    /// </summary>
    public IExecutor Inner => inner;

    public async Task<BuildResult> ExecuteAsync(
        ActionGraph graph,
        IProgress<BuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!ct.CanBeCanceled)
        {
            return await inner.ExecuteAsync(graph, progress, buildCancellation);
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, buildCancellation);
        return await inner.ExecuteAsync(graph, progress, linked.Token);
    }
}
