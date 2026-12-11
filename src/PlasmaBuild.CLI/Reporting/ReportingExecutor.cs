// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.CLI.Reporting;

/// <summary>
/// Executor decorator that reports every action to a <see cref="BuildSession"/>. In a dry run it plans the graph
/// and returns without executing anything.
/// </summary>
internal sealed class ReportingExecutor(IExecutor inner, BuildSession session) : IExecutor
{
    public string Name => inner.Name;

    public int MaxParallelism => inner.MaxParallelism;

    public async Task<BuildResult> ExecuteAsync(
        ActionGraph graph,
        IProgress<BuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        var record = session.CurrentTargetRecord(graph);
        record.Graph = graph;

        if (session.DryRun)
        {
            var plan = ActionGraphPlan.Create(graph, session.Options.Force);
            record.Plan = plan;
            var dryRunResult = new BuildResult
            {
                Success = true,
                TotalDuration = TimeSpan.Zero,
                TotalActions = graph.Count,
                SuccessfulActions = 0,
                FailedActions = 0,
                SkippedActions = plan.Count(item => !item.WillRun),
                CachedActions = 0
            };
            record.Result = dryRunResult;
            return dryRunResult;
        }

        var result = await inner.ExecuteAsync(graph, new ObservingProgress(session, progress), ct);
        record.Result = result;
        return result;
    }

    /// <summary>
    /// Records action start and end times as the executor reports them, then forwards the report. Executors
    /// report synchronously, so the times are taken when the action actually starts and ends.
    /// </summary>
    private sealed class ObservingProgress(BuildSession session, IProgress<BuildProgress>? next) : IProgress<BuildProgress>
    {
        public void Report(BuildProgress value)
        {
            if (value.CurrentAction is { } action)
            {
                if (value.LastResult is { } result)
                {
                    session.ActionCompleted(action, result);
                }
                else
                {
                    session.ActionStarted(action);
                }
            }

            next?.Report(value);
        }
    }
}
