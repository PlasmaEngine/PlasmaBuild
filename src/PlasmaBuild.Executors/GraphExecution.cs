// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using System.Threading.Channels;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Executors.Caching;

namespace PlasmaBuild.Executors;

/// <summary>
/// Scheduling loop shared by the executors. A single orchestrator owns the ready queue and all graph state;
/// workers run actions and post their results back, so no graph-wide scan or lock is needed per action.
/// </summary>
internal static class GraphExecution
{
    /// <summary>
    /// How the loop starts and runs actions.
    /// </summary>
    internal sealed class Settings
    {
        /// <summary>
        /// Runs an out-of-date action. Executors that wait for their own slots check the gate once they hold
        /// one and return null, without running the action, when it has closed after a failure.
        /// </summary>
        public required Func<BuildAction, ExecutionGate, CancellationToken, Task<ActionResult?>> Execute { get; init; }

        /// <summary>
        /// Slot acquired before an action starts and released when it finishes, shared by every graph an
        /// executor runs. Null when <see cref="Execute"/> limits its own concurrency.
        /// </summary>
        public SemaphoreSlim? Slots { get; init; }

        /// <summary>
        /// Whether actions that do not depend on a failed action keep starting after a failure.
        /// </summary>
        public bool KeepGoing { get; init; }

        /// <summary>
        /// Maximum concurrent up-to-date checks.
        /// </summary>
        public int FreshnessParallelism { get; init; } = Environment.ProcessorCount;

        /// <summary>
        /// Learned durations used for priorities and updated with measured durations.
        /// </summary>
        public ActionDurationHistory? Durations { get; init; }

        /// <summary>
        /// Build cache tried before <see cref="Execute"/> and updated after it succeeds.
        /// </summary>
        public ActionOutputCache? Cache { get; init; }
    }

    /// <summary>
    /// Open while new actions may start; closed after a failure unless the build keeps going.
    /// </summary>
    internal sealed class ExecutionGate(bool keepGoing)
    {
        private volatile bool _closed;

        public bool IsOpen => !_closed;

        /// <summary>
        /// Closes the gate when <paramref name="result"/> failed and the build does not keep going. Executors call
        /// this before releasing their own slot, so an action waiting for that slot sees the failure.
        /// </summary>
        public void Observe(ActionResult? result)
        {
            if (!keepGoing && result is { Success: false })
                _closed = true;
        }
    }

    private readonly record struct Completion(BuildAction Action, ActionResult? Result, bool Cancelled);

    public static async Task<BuildResult> RunAsync(
        ActionGraph graph,
        Settings settings,
        IProgress<BuildProgress>? progress,
        CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        var totalActions = graph.Count;
        var results = new List<ActionResult>();
        var skippedCount = 0;
        var cachedCount = 0;
        var running = 0;
        var stopScheduling = false;
        var gate = new ExecutionGate(settings.KeepGoing);

        if (settings.Durations != null)
            graph.ComputePriorities(settings.Durations.Estimate);
        var queue = new ActionReadyQueue(graph);
        var runnable = new PriorityQueue<BuildAction, (int Priority, string Id)>(RunnableOrder.Instance);
        var completions = Channel.CreateUnbounded<Completion>();
        using var slotCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task? slotWait = null;
        Task<bool>? completionWait = null;

        void Report(BuildAction action, ActionResult? result) => progress?.Report(new BuildProgress
        {
            CompletedActions = results.Count + skippedCount,
            TotalActions = totalActions,
            ActiveActions = running,
            CurrentAction = action,
            LastResult = result
        });

        void Start(BuildAction action)
        {
            action.Status = ActionStatus.Executing;
            running++;
            Report(action, null);
            _ = Task.Run(async () =>
            {
                Completion completion;
                try
                {
                    completion = new Completion(action, await ExecuteAndCommitAsync(action, settings, gate, ct), false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    completion = new Completion(action, null, true);
                }
                catch (Exception exception)
                {
                    // The orchestrator waits for every started action, so a worker must always report back.
                    completion = new Completion(action, Failure(action, exception, null), false);
                }
                finally
                {
                    settings.Slots?.Release();
                }

                completions.Writer.TryWrite(completion);
            }, CancellationToken.None);
        }

        void Complete(Completion completion)
        {
            running--;
            var action = completion.Action;
            if (completion.Cancelled || completion.Result == null)
            {
                action.Status = ActionStatus.Pending;
                return;
            }

            var result = completion.Result;
            results.Add(result);
            if (result.Success)
            {
                action.Status = result.WasCached ? ActionStatus.Cached : ActionStatus.Completed;
                if (result.WasCached)
                    cachedCount++;
                else
                    settings.Durations?.Record(action, result.Duration);
                queue.MarkSucceeded(action);
            }
            else
            {
                queue.MarkFailed(action);
                gate.Observe(result);
                stopScheduling = !settings.KeepGoing;
            }

            Report(action, result);
        }

        try
        {
            while (true)
            {
                // Decide freshness only after every dependency has finished: a generator that just ran may
                // have changed an input. Up-to-date actions complete at once and can make more actions ready.
                while (!stopScheduling && queue.ReadyCount > 0 && !ct.IsCancellationRequested)
                {
                    var batch = new List<BuildAction>(queue.ReadyCount);
                    while (queue.TryDequeue(out var ready))
                        batch.Add(ready);

                    var fresh = new bool[batch.Count];
                    await Parallel.ForAsync(0, batch.Count, new ParallelOptions
                    {
                        MaxDegreeOfParallelism = Math.Max(1, settings.FreshnessParallelism),
                        CancellationToken = ct
                    }, (index, _) =>
                    {
                        fresh[index] = graph.IsUpToDate(batch[index]);
                        return ValueTask.CompletedTask;
                    });

                    for (var index = 0; index < batch.Count; index++)
                    {
                        var action = batch[index];
                        if (fresh[index])
                        {
                            action.Status = ActionStatus.Skipped;
                            skippedCount++;
                            queue.MarkSucceeded(action);
                        }
                        else
                        {
                            runnable.Enqueue(action, (action.Priority, action.Id));
                        }
                    }
                }

                while (!stopScheduling && runnable.Count > 0 && !ct.IsCancellationRequested)
                {
                    if (settings.Slots != null)
                    {
                        slotWait ??= settings.Slots.WaitAsync(slotCancellation.Token);
                        if (!slotWait.IsCompleted)
                            break;
                        var acquired = slotWait;
                        slotWait = null;
                        await acquired;
                    }

                    Start(runnable.Dequeue());
                }

                if (running == 0 && (stopScheduling || runnable.Count == 0 || ct.IsCancellationRequested))
                    break;

                // Wait until one of our actions finishes or, when every slot is busy, a slot frees up.
                if (running > 0)
                    completionWait ??= completions.Reader.WaitToReadAsync(ct).AsTask();
                var waitForSlot = slotWait != null && !stopScheduling;
                if (waitForSlot && completionWait != null)
                    await Task.WhenAny(completionWait, slotWait!);
                else if (waitForSlot)
                    await Task.WhenAny(slotWait!);
                else
                    await Task.WhenAny(completionWait!);
                ct.ThrowIfCancellationRequested();

                if (completionWait is { IsCompleted: true })
                    completionWait = null;
                while (completions.Reader.TryRead(out var completion))
                    Complete(completion);
            }
        }
        finally
        {
            await slotCancellation.CancelAsync();
            if (slotWait != null)
            {
                try
                {
                    await slotWait;
                    settings.Slots!.Release();
                }
                catch (OperationCanceledException)
                {
                    // The wait was abandoned before a slot was acquired.
                }
            }

            // Never return while an action can still be writing outputs. Cancelled actions kill their
            // processes, so this does not wait for them to finish normally.
            while (running > 0)
            {
                Complete(await completions.Reader.ReadAsync(CancellationToken.None));
            }

            settings.Durations?.Save();
            if (settings.Cache != null)
                await settings.Cache.FlushAsync(CancellationToken.None);
        }

        ct.ThrowIfCancellationRequested();
        stopwatch.Stop();

        var successCount = results.Count(result => result.Success);
        return new BuildResult
        {
            Success = results.Count - successCount == 0,
            TotalDuration = stopwatch.Elapsed,
            TotalActions = totalActions,
            SuccessfulActions = successCount,
            FailedActions = results.Count - successCount,
            SkippedActions = skippedCount,
            CachedActions = cachedCount,
            ActionResults = results,
            OutputFiles = graph.Actions
                .Where(action => action.Status is ActionStatus.Completed or ActionStatus.Cached)
                .SelectMany(action => action.Outputs.Select(output => output.Path))
                .ToList()
        };
    }

    private static async Task<ActionResult?> ExecuteAndCommitAsync(
        BuildAction action,
        Settings settings,
        ExecutionGate gate,
        CancellationToken ct)
    {
        ActionResult? result;
        try
        {
            result = await ExecuteOrRestoreAsync(action, settings, gate, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Failure(action, exception, null);
        }

        if (result is not { Success: true })
            return result;

        try
        {
            // Incremental state is committed only after success, so a failed action is retried next build.
            await action.CommitIncrementalInputStateAsync(ct);
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Failure(action, exception, result);
        }
    }

    /// <summary>
    /// Restores the action from the build cache when it holds a result, otherwise runs it and stores the result.
    /// The lookup happens here, after every dependency finished, so generated inputs are hashed as the action
    /// reads them; it never depends on whether the action looked out of date.
    /// </summary>
    private static async Task<ActionResult?> ExecuteOrRestoreAsync(
        BuildAction action,
        Settings settings,
        ExecutionGate gate,
        CancellationToken ct)
    {
        if (settings.Cache == null || !gate.IsOpen)
            return await settings.Execute(action, gate, ct);

        var lookup = await settings.Cache.LookupAsync(action, ct);
        if (lookup.Result != null)
            return lookup.Result;

        var startedUtc = DateTime.UtcNow;
        var result = await settings.Execute(action, gate, ct);
        if (result is { Success: true })
            await settings.Cache.StoreAsync(lookup, result, startedUtc, ct);

        return result;
    }

    private static ActionResult Failure(BuildAction action, Exception exception, ActionResult? result) => new()
    {
        Action = action,
        Success = false,
        Duration = result?.Duration ?? TimeSpan.Zero,
        StandardOutput = result?.StandardOutput ?? string.Empty,
        StandardError = string.IsNullOrEmpty(result?.StandardError)
            ? exception.Message
            : $"{result.StandardError}{Environment.NewLine}{exception.Message}",
        ExitCode = result?.ExitCode ?? -1,
        WasCached = result?.WasCached ?? false,
        WasRemote = result?.WasRemote ?? false,
        RemoteAgentId = result?.RemoteAgentId
    };

    private sealed class RunnableOrder : IComparer<(int Priority, string Id)>
    {
        public static RunnableOrder Instance { get; } = new();

        public int Compare((int Priority, string Id) x, (int Priority, string Id) y)
        {
            var priority = x.Priority.CompareTo(y.Priority);
            return priority != 0 ? priority : string.CompareOrdinal(x.Id, y.Id);
        }
    }
}
