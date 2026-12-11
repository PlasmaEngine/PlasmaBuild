using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Executors;

/// <summary>
/// Runs independent targets concurrently, after their dependency closures complete.
/// Executors passed to the build callback must share a process concurrency budget.
/// </summary>
public static class TargetScheduler
{
    /// <summary>
    /// Stops scheduling after a failure and drains work already in flight, unless
    /// <paramref name="keepGoing"/> is set: then every target that does not depend on a failed target
    /// is still built. Targets claiming the same output resource are serialized, including graph generation.
    /// </summary>
    public static async Task<bool> ExecuteAsync(
        TargetRules root,
        IReadOnlyList<TargetRules> allTargets,
        int maxParallelTargets,
        Func<TargetRules, Task<bool>> build,
        Func<TargetRules, IEnumerable<string>>? outputResources = null,
        bool keepGoing = false,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxParallelTargets, 1);
        var pending = TargetDependencyResolver.ResolveBuildOrder(root, allTargets).ToList();
        var dependencies = pending.ToDictionary(target => target, target =>
            TargetDependencyResolver.ResolveBuildOrder(target, allTargets).Where(item => item != target).ToArray());
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var resources = pending.ToDictionary(target => target, target =>
            (outputResources?.Invoke(target) ?? []).ToHashSet(comparer));
        var completed = new HashSet<TargetRules>();
        var running = new Dictionary<TargetRules, Task<bool>>();
        var success = true;

        try
        {
            while (pending.Count > 0 || running.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (success || keepGoing)
                {
                    // A target whose dependency failed never has all dependencies completed, so it is never started.
                    foreach (var target in pending.ToArray())
                    {
                        if (running.Count >= maxParallelTargets) break;
                        if (!dependencies[target].All(completed.Contains)) continue;
                        if (running.Keys.Any(active => resources[active].Overlaps(resources[target]))) continue;

                        pending.Remove(target);
                        running.Add(target, build(target));
                    }
                }

                if (running.Count == 0)
                {
                    if (!success) break;
                    throw new InvalidOperationException("No target can be scheduled; dependency plan is incomplete.");
                }

                await Task.WhenAny(running.Values);
                foreach (var (target, task) in running.Where(pair => pair.Value.IsCompleted).ToArray())
                {
                    var result = await task;
                    running.Remove(target);
                    if (result) completed.Add(target);
                    else success = false;
                }
            }
            return success;
        }
        finally
        {
            // Never return while another target can still be writing outputs.
            await Task.WhenAll(running.Values);
        }
    }
}
