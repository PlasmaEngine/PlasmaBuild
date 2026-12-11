// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Schedules the pending actions of a graph with per-action counters of unfinished dependencies, so finding
/// ready work costs time proportional to the edges that finish rather than a scan of the whole graph.
/// Ready actions are returned with the lowest <see cref="BuildAction.Priority"/> first, then by id. Not thread-safe.
/// </summary>
public sealed class ActionReadyQueue
{
    private readonly Dictionary<BuildAction, int> _unfinishedDependencies = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<BuildAction> _finished = new(ReferenceEqualityComparer.Instance);
    private readonly PriorityQueue<BuildAction, (int Priority, string Id)> _ready = new(ReadyOrder.Instance);

    /// <summary>
    /// Creates a queue for the actions of <paramref name="graph"/> that are still <see cref="ActionStatus.Pending"/>.
    /// A dependency counts as finished when it completed, was restored from a cache or was up to date.
    /// Pending actions that depend on a failed action are marked failed immediately.
    /// </summary>
    public ActionReadyQueue(ActionGraph graph)
    {
        var pending = graph.Actions.Where(action => action.Status == ActionStatus.Pending).ToList();
        foreach (var action in pending)
        {
            _unfinishedDependencies[action] = action.Dependencies.Count(dependency => !IsSuccessful(dependency.Status));
        }

        foreach (var action in pending)
        {
            if (action.Status == ActionStatus.Pending &&
                action.Dependencies.Any(dependency => dependency.Status == ActionStatus.Failed))
            {
                MarkFailed(action);
            }
        }

        foreach (var action in pending)
        {
            if (action.Status == ActionStatus.Pending && _unfinishedDependencies[action] == 0)
            {
                _ready.Enqueue(action, (action.Priority, action.Id));
            }
        }
    }

    /// <summary>
    /// Number of scheduled actions that have not yet succeeded or failed.
    /// </summary>
    public int Remaining => _unfinishedDependencies.Count - _finished.Count;

    /// <summary>
    /// Number of actions whose dependencies have all succeeded and that have not been dequeued.
    /// </summary>
    public int ReadyCount => _ready.Count;

    /// <summary>
    /// Takes the ready action with the lowest priority value.
    /// </summary>
    public bool TryDequeue(out BuildAction action) => _ready.TryDequeue(out action!, out _);

    /// <summary>
    /// Records that <paramref name="action"/> succeeded and makes dependants whose dependencies have all
    /// succeeded ready.
    /// </summary>
    public void MarkSucceeded(BuildAction action)
    {
        if (!_unfinishedDependencies.ContainsKey(action) || !_finished.Add(action))
            return;

        foreach (var dependent in action.Dependents)
        {
            if (!_unfinishedDependencies.TryGetValue(dependent, out var count) ||
                dependent.Status != ActionStatus.Pending)
                continue;

            _unfinishedDependencies[dependent] = --count;
            if (count == 0)
            {
                _ready.Enqueue(dependent, (dependent.Priority, dependent.Id));
            }
        }
    }

    /// <summary>
    /// Records that <paramref name="action"/> failed and marks every pending action that depends on it,
    /// directly or indirectly, as failed. Returns the dependants marked failed.
    /// </summary>
    public IReadOnlyList<BuildAction> MarkFailed(BuildAction action)
    {
        var blocked = new List<BuildAction>();
        action.Status = ActionStatus.Failed;
        if (_unfinishedDependencies.ContainsKey(action))
            _finished.Add(action);

        var stack = new Stack<BuildAction>(action.Dependents);
        while (stack.Count > 0)
        {
            var dependent = stack.Pop();
            if (!_unfinishedDependencies.ContainsKey(dependent) || dependent.Status != ActionStatus.Pending)
                continue;

            dependent.Status = ActionStatus.Failed;
            _finished.Add(dependent);
            blocked.Add(dependent);
            foreach (var next in dependent.Dependents)
            {
                stack.Push(next);
            }
        }

        return blocked;
    }

    private static bool IsSuccessful(ActionStatus status) =>
        status is ActionStatus.Completed or ActionStatus.Cached or ActionStatus.Skipped;

    private sealed class ReadyOrder : IComparer<(int Priority, string Id)>
    {
        public static ReadyOrder Instance { get; } = new();

        public int Compare((int Priority, string Id) x, (int Priority, string Id) y)
        {
            var priority = x.Priority.CompareTo(y.Priority);
            return priority != 0 ? priority : string.CompareOrdinal(x.Id, y.Id);
        }
    }
}
