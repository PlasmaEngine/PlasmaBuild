// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Represents the directed acyclic graph (DAG) of build actions.
/// Provides dependency resolution, topological ordering, and scheduling.
/// </summary>
public sealed class ActionGraph
{
    private readonly ConcurrentDictionary<string, BuildAction> _actions = new();
    private readonly ConcurrentDictionary<(string Dependent, string Dependency), byte> _orderOnlyDependencies = new();
    private readonly ConcurrentQueue<GraphDiagnostic> _diagnostics = new();
    private readonly object _lock = new();
    private List<BuildAction>? _cachedTopologicalOrder;
    
    /// <summary>
    /// All actions in the graph.
    /// </summary>
    public IReadOnlyCollection<BuildAction> Actions => _actions.Values.ToList();
    
    /// <summary>
    /// Total number of actions.
    /// </summary>
    public int Count => _actions.Count;
    
    /// <summary>
    /// Warnings found while the graph was built, in the order they were found.
    /// </summary>
    public IReadOnlyList<GraphDiagnostic> Diagnostics => _diagnostics.ToList();

    /// <summary>
    /// Records a warning found while building the graph. Safe to call from several threads.
    /// </summary>
    public void AddDiagnostic(GraphDiagnostic diagnostic) => _diagnostics.Enqueue(diagnostic);

    /// <summary>
    /// Adds an action to the graph.
    /// </summary>
    public void AddAction(BuildAction action)
    {
        if (!_actions.TryAdd(action.Id, action))
            throw new InvalidOperationException($"Action with ID '{action.Id}' already exists.");
        
        lock (_lock)
        {
            _cachedTopologicalOrder = null;
        }
    }
    
    /// <summary>
    /// Gets an action by ID.
    /// </summary>
    public BuildAction? GetAction(string id) => _actions.GetValueOrDefault(id);
    
    /// <summary>
    /// Adds a dependency between two actions.
    /// </summary>
    public void AddDependency(string dependentId, string dependencyId)
    {
        if (!_actions.TryGetValue(dependentId, out var dependent))
            throw new InvalidOperationException($"Action '{dependentId}' not found.");
        if (!_actions.TryGetValue(dependencyId, out var dependency))
            throw new InvalidOperationException($"Action '{dependencyId}' not found.");
        
        if (!dependent.Dependencies.Contains(dependency))
        {
            dependent.Dependencies.Add(dependency);
            dependency.Dependents.Add(dependent);
            
            lock (_lock)
            {
                _cachedTopologicalOrder = null;
            }
        }
    }
    
    /// <summary>
    /// Adds a dependency that only orders execution: <paramref name="dependent"/> runs after
    /// <paramref name="dependency"/>, but the dependency running does not make the dependent stale.
    /// Use it when the dependent does not consume any of the dependency's outputs.
    /// </summary>
    public void AddOrderOnlyDependency(BuildAction dependent, BuildAction dependency)
    {
        if (!dependent.Dependencies.Contains(dependency))
        {
            dependent.Dependencies.Add(dependency);
            dependency.Dependents.Add(dependent);
        }

        _orderOnlyDependencies[(dependent.Id, dependency.Id)] = 0;
        lock (_lock)
        {
            _cachedTopologicalOrder = null;
        }
    }

    /// <summary>
    /// Whether the edge from <paramref name="dependent"/> to <paramref name="dependency"/> only orders execution.
    /// </summary>
    public bool IsOrderOnlyDependency(BuildAction dependent, BuildAction dependency) =>
        _orderOnlyDependencies.ContainsKey((dependent.Id, dependency.Id));

    /// <summary>
    /// Computes every action's digest, dependencies first. Order-only dependencies are left out of their
    /// dependents' digests.
    /// </summary>
    public void ComputeDigests(IDigestCalculator calculator)
    {
        foreach (var action in GetTopologicalOrder())
        {
            action.ComputeDigest(calculator, dependency => IsOrderOnlyDependency(action, dependency));
        }
    }

    /// <summary>
    /// Gets actions in topological order (dependencies first).
    /// </summary>
    public IReadOnlyList<BuildAction> GetTopologicalOrder()
    {
        lock (_lock)
        {
            if (_cachedTopologicalOrder != null)
                return _cachedTopologicalOrder;
            
            var result = new List<BuildAction>();
            var visited = new HashSet<string>();
            var visiting = new HashSet<string>();
            
            foreach (var action in _actions.Values)
            {
                if (!visited.Contains(action.Id))
                {
                    TopologicalSort(action, visited, visiting, result);
                }
            }
            
            _cachedTopologicalOrder = result;
            return result;
        }
    }
    
    private void TopologicalSort(BuildAction action, HashSet<string> visited, HashSet<string> visiting, List<BuildAction> result)
    {
        if (visited.Contains(action.Id))
            return;
        
        if (visiting.Contains(action.Id))
            throw new InvalidOperationException($"Circular dependency detected involving action '{action.Id}'.");
        
        visiting.Add(action.Id);
        
        foreach (var dep in action.Dependencies)
        {
            TopologicalSort(dep, visited, visiting, result);
        }
        
        visiting.Remove(action.Id);
        visited.Add(action.Id);
        result.Add(action);
    }
    
    /// <summary>
    /// Gets actions that are ready to execute (all dependencies completed).
    /// </summary>
    public IReadOnlyList<BuildAction> GetReadyActions()
    {
        return _actions.Values
            .Where(a => a.Status == ActionStatus.Pending && 
                        a.Dependencies.All(d => d.Status is ActionStatus.Completed or ActionStatus.Cached or ActionStatus.Skipped))
            .ToList();
    }
    
    /// <summary>
    /// Checks if all actions are complete.
    /// </summary>
    public bool IsComplete => _actions.Values.All(a => 
        a.Status is ActionStatus.Completed or ActionStatus.Failed or ActionStatus.Skipped or ActionStatus.Cached);
    
    /// <summary>
    /// Checks if any action has failed.
    /// </summary>
    public bool HasFailures => _actions.Values.Any(a => a.Status == ActionStatus.Failed);
    
    /// <summary>
    /// Gets the critical path (longest chain of dependencies).
    /// </summary>
    public IReadOnlyList<BuildAction> GetCriticalPath()
    {
        var longestPath = new Dictionary<string, (double Length, BuildAction? Next)>();
        
        // Initialize with estimated durations
        foreach (var action in _actions.Values)
        {
            longestPath[action.Id] = (action.EstimatedDuration.TotalSeconds, null);
        }
        
        // Process in reverse topological order
        var order = GetTopologicalOrder().Reverse().ToList();
        foreach (var action in order)
        {
            foreach (var dep in action.Dependencies)
            {
                var newLength = longestPath[action.Id].Length + dep.EstimatedDuration.TotalSeconds;
                if (newLength > longestPath[dep.Id].Length)
                {
                    longestPath[dep.Id] = (newLength, action);
                }
            }
        }
        
        // Find the starting point (action with longest path)
        var start = longestPath.OrderByDescending(x => x.Value.Length).First();
        
        // Build the path
        var path = new List<BuildAction>();
        var current = _actions.GetValueOrDefault(start.Key);
        while (current != null)
        {
            path.Add(current);
            current = longestPath[current.Id].Next;
        }
        
        return path;
    }
    
    /// <summary>
    /// Assigns priority to actions based on critical path analysis, using each action's
    /// <see cref="BuildAction.EstimatedDuration"/>. Lower priority number = should execute sooner.
    /// </summary>
    public void ComputePriorities() => ComputePriorities(action => action.EstimatedDuration);

    /// <summary>
    /// Assigns each action a priority equal to the negated length, in milliseconds, of the longest chain of
    /// estimated durations from the start of the action to the end of the graph. Starting the actions with the
    /// longest remaining chain first keeps the critical path busy, which shortens parallel builds.
    /// Lower priority number = should execute sooner.
    /// </summary>
    public void ComputePriorities(Func<BuildAction, TimeSpan> estimate)
    {
        var order = GetTopologicalOrder();
        var remaining = new Dictionary<BuildAction, double>(order.Count, ReferenceEqualityComparer.Instance);
        for (var index = order.Count - 1; index >= 0; index--)
        {
            var action = order[index];
            var longestDependant = 0.0;
            foreach (var dependent in action.Dependents)
            {
                if (remaining.TryGetValue(dependent, out var length) && length > longestDependant)
                    longestDependant = length;
            }

            var total = Math.Max(0, estimate(action).TotalMilliseconds) + longestDependant;
            remaining[action] = total;
            action.Priority = -(int)Math.Min(int.MaxValue, Math.Round(total));
        }
    }
    
    /// <summary>
    /// Checks if an action is up-to-date based on content state and input/output timestamps.
    /// </summary>
    public bool IsUpToDate(BuildAction action) => GetOutOfDateReason(action) == null;

    /// <summary>
    /// Returns why an action is out of date, or null when it is up to date. Makes the same decision as
    /// <see cref="IsUpToDate"/>, checking in the same order, and reports the first reason found.
    /// </summary>
    public OutOfDateReason? GetOutOfDateReason(BuildAction action)
    {
        if (action.Outputs.Count == 0)
            return new OutOfDateReason(OutOfDateReasonKind.NoOutputs);

        // Content fingerprints are authoritative. Timestamps remain the cheap
        // common-case check, but cannot hide a change whose timestamp was retained.
        if (action.Inputs.FirstOrDefault(i => i.ForceOutOfDate) is { } forcedInput)
        {
            // Content-state inputs ignore timestamps: without pending state there was no dependency file to
            // fingerprint. Other forced inputs are response files whose command line changed.
            var kind = !forcedInput.IgnoreTimestamp ? OutOfDateReasonKind.CommandChanged
                : forcedInput.PendingContentState == null ? OutOfDateReasonKind.NoDependencyInformation
                : OutOfDateReasonKind.ContentChanged;
            return new OutOfDateReason(kind, forcedInput.Path);
        }

        // Order-only dependencies (such as pre-build steps whose outputs this action does
        // not consume) sequence execution but never make this action stale.
        var dependencies = action.Dependencies
            .Where(dependency => !IsOrderOnlyDependency(action, dependency))
            .ToList();

        // A dependency that produced outputs during this execution invalidates its
        // consumer even if the producer intentionally preserved output timestamps.
        if (dependencies.FirstOrDefault(dependency =>
                dependency.Outputs.Count > 0 &&
                dependency.Status is ActionStatus.Completed or ActionStatus.Cached) is { } rebuiltDependency)
            return new OutOfDateReason(OutOfDateReasonKind.DependencyRebuilt, Dependency: rebuiltDependency);

        // If any output doesn't exist, not up-to-date
        if (action.Outputs.FirstOrDefault(o => !File.Exists(o.Path)) is { } missingOutput)
            return new OutOfDateReason(OutOfDateReasonKind.MissingOutput, missingOutput.Path);

        if (action.Inputs.FirstOrDefault(i => !File.Exists(i.Path)) is { } missingInput)
            return new OutOfDateReason(OutOfDateReasonKind.MissingInput, missingInput.Path);

        if (dependencies.SelectMany(d => d.Outputs).FirstOrDefault(o => !File.Exists(o.Path)) is { } missingDependencyOutput)
            return new OutOfDateReason(OutOfDateReasonKind.MissingDependencyOutput, missingDependencyOutput.Path);

        // Get the oldest output timestamp
        var oldestOutput = action.Outputs
            .Select(o => File.GetLastWriteTimeUtc(o.Path))
            .Min();

        // Get the newest input timestamp
        var newestInput = DateTime.MinValue;
        string? newestInputPath = null;
        foreach (var input in action.Inputs.Where(i => !i.IgnoreTimestamp && File.Exists(i.Path)))
        {
            var inputTime = File.GetLastWriteTimeUtc(input.Path);
            if (newestInputPath == null || inputTime > newestInput)
            {
                newestInput = inputTime;
                newestInputPath = input.Path;
            }
        }

        // Also check dependency outputs
        foreach (var dep in dependencies)
        {
            foreach (var output in dep.Outputs)
            {
                if (File.Exists(output.Path))
                {
                    var depTime = File.GetLastWriteTimeUtc(output.Path);
                    if (depTime > newestInput)
                    {
                        newestInput = depTime;
                        newestInputPath = output.Path;
                    }
                }
            }
        }

        return oldestOutput > newestInput
            ? null
            : new OutOfDateReason(OutOfDateReasonKind.NewerInput, newestInputPath);
    }
    
    /// <summary>
    /// Marks up-to-date actions as skipped.
    /// </summary>
    public int MarkUpToDateActionsAsSkipped()
    {
        var skipped = 0;
        foreach (var action in GetTopologicalOrder())
        {
            if (action.Status == ActionStatus.Pending && IsUpToDate(action))
            {
                action.Status = ActionStatus.Skipped;
                skipped++;
            }
        }
        return skipped;
    }
    
    /// <summary>
    /// Resets all action statuses to pending.
    /// </summary>
    public void Reset()
    {
        foreach (var action in _actions.Values)
        {
            action.Status = ActionStatus.Pending;
        }
    }
    
    /// <summary>
    /// Gets statistics about the graph.
    /// </summary>
    public GraphStatistics GetStatistics()
    {
        var actions = _actions.Values.ToList();
        return new GraphStatistics
        {
            TotalActions = actions.Count,
            CompileActions = actions.Count(a => a.Type == ActionType.Compile),
            LinkActions = actions.Count(a => a.Type == ActionType.Link),
            ArchiveActions = actions.Count(a => a.Type == ActionType.Archive),
            OtherActions = actions.Count(a => a.Type is ActionType.Copy or ActionType.Custom),
            TotalDependencies = actions.Sum(a => a.Dependencies.Count),
            MaxDepth = GetMaxDepth(),
            EstimatedSerialDuration = TimeSpan.FromSeconds(actions.Sum(a => a.EstimatedDuration.TotalSeconds)),
            EstimatedParallelDuration = TimeSpan.FromSeconds(GetCriticalPath().Sum(a => a.EstimatedDuration.TotalSeconds))
        };
    }
    
    private int GetMaxDepth()
    {
        var depths = new Dictionary<string, int>();
        foreach (var action in GetTopologicalOrder())
        {
            var maxDepth = action.Dependencies.Count > 0 
                ? action.Dependencies.Max(d => depths.GetValueOrDefault(d.Id, 0)) + 1 
                : 0;
            depths[action.Id] = maxDepth;
        }
        return depths.Values.DefaultIfEmpty(0).Max();
    }
}

/// <summary>
/// Statistics about the action graph.
/// </summary>
public sealed class GraphStatistics
{
    public int TotalActions { get; init; }
    public int CompileActions { get; init; }
    public int LinkActions { get; init; }
    public int ArchiveActions { get; init; }
    public int OtherActions { get; init; }
    public int TotalDependencies { get; init; }
    public int MaxDepth { get; init; }
    public TimeSpan EstimatedSerialDuration { get; init; }
    public TimeSpan EstimatedParallelDuration { get; init; }
}
