// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Type of build action.
/// </summary>
public enum ActionType
{
    Compile,
    Link,
    Archive,
    Copy,
    Custom,
    GeneratePCH
}

/// <summary>
/// Status of an action during execution.
/// </summary>
public enum ActionStatus
{
    Pending,
    Ready,
    Executing,
    Completed,
    Failed,
    Skipped,
    Cached
}

/// <summary>
/// Represents a single build action in the action graph.
/// </summary>
public sealed class BuildAction
{
    private static readonly object IncrementalStateLock = new();

    public required string Id { get; init; }
    public required ActionType Type { get; init; }
    public required string Description { get; init; }
    public required string CommandLine { get; init; }
    public Func<BuildStepContext, CancellationToken, Task<BuildStepResult>>? ManagedAction { get; init; }

    /// <summary>
    /// Optional work that commits action-specific incremental state after successful
    /// execution. It is never invoked after failure or cancellation.
    /// </summary>
    public Func<CancellationToken, Task>? SuccessfulExecutionCallback { get; init; }
    public required string WorkingDirectory { get; init; }
    
    /// <summary>
    /// Input files this action depends on.
    /// </summary>
    public IReadOnlyList<FileItem> Inputs { get; init; } = [];
    
    /// <summary>
    /// Output files this action produces.
    /// </summary>
    public IReadOnlyList<FileItem> Outputs { get; init; } = [];
    
    /// <summary>
    /// Actions that must complete before this action can execute.
    /// </summary>
    public List<BuildAction> Dependencies { get; } = [];
    
    /// <summary>
    /// Actions that depend on this action.
    /// </summary>
    public List<BuildAction> Dependents { get; } = [];
    
    /// <summary>
    /// Environment variables for this action.
    /// </summary>
    public Dictionary<string, string> Environment { get; init; } = [];
    
    /// <summary>
    /// Module this action belongs to.
    /// </summary>
    public string? ModuleName { get; init; }
    
    /// <summary>
    /// Whether this action can be executed remotely.
    /// </summary>
    public bool CanExecuteRemotely { get; init; } = true;

    /// <summary>
    /// Whether a non-zero exit code should be treated as successful.
    /// </summary>
    public bool ContinueOnError { get; init; } = false;

    /// <summary>
    /// Files the action may write besides <see cref="Outputs"/>, such as debug databases or import libraries.
    /// They take no part in freshness checks. The build cache stores the ones an execution wrote and restores
    /// them with the outputs.
    /// </summary>
    public IReadOnlyList<string> SideOutputs { get; init; } = [];

    /// <summary>
    /// Header dependency file the compiler writes for this action, or null. The build cache keys the action by
    /// the headers listed there and recreates the file when it restores the outputs.
    /// </summary>
    public string? DependencyFile { get; init; }

    /// <summary>
    /// Format of <see cref="DependencyFile"/>.
    /// </summary>
    public CompilerDependencyFormat DependencyFormat { get; init; }
    
    /// <summary>
    /// Estimated execution time (for scheduling).
    /// </summary>
    public TimeSpan EstimatedDuration { get; init; } = TimeSpan.FromSeconds(5);
    
    /// <summary>
    /// Priority for scheduling (lower = higher priority).
    /// </summary>
    public int Priority { get; set; } = 0;
    
    /// <summary>
    /// Current status of this action.
    /// </summary>
    public ActionStatus Status { get; set; } = ActionStatus.Pending;
    
    /// <summary>
    /// Digest of the action for caching.
    /// </summary>
    public ContentDigest? ActionDigest { get; set; }
    
    /// <summary>
    /// Computes the action digest based on inputs, command, and environment.
    /// </summary>
    /// <param name="calculator">Digest calculator.</param>
    /// <param name="isOrderOnlyDependency">
    /// Dependencies that only order execution (see <see cref="ActionGraph.AddOrderOnlyDependency"/>); their digests
    /// are left out, so changing such a step does not change this action's digest.
    /// </param>
    public ContentDigest ComputeDigest(IDigestCalculator calculator, Func<BuildAction, bool>? isOrderOnlyDependency = null)
    {
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var generatedInputs = Dependencies
            .SelectMany(dependency => dependency.Outputs.Select(output =>
                (Path: System.IO.Path.GetFullPath(output.Path), Digest: dependency.ActionDigest)))
            .GroupBy(item => item.Path, pathComparer)
            .ToDictionary(group => group.Key, group => group.First().Digest, pathComparer);
        var inputFingerprints = Inputs.Select(input =>
        {
            var fullPath = System.IO.Path.GetFullPath(input.Path);
            if (input.PendingContentState != null)
                return $"{fullPath}:pending:{input.PendingContentState}";
            if (generatedInputs.TryGetValue(fullPath, out var producerDigest))
                return $"{fullPath}:generated:{producerDigest}";
            if (input.Digest.HasValue)
                return $"{fullPath}:{input.Digest.Value}";
            if (!File.Exists(fullPath))
                return $"{fullPath}:missing";
            using var stream = File.OpenRead(fullPath);
            input.Digest = calculator.ComputeDigest(stream);
            return $"{fullPath}:{input.Digest.Value}";
        });
        var dependencies = Dependencies
            .Where(dependency => isOrderOnlyDependency?.Invoke(dependency) != true)
            .OrderBy(dependency => dependency.Description, StringComparer.Ordinal)
            .Select(dependency => dependency.ActionDigest?.ToString() ?? "missing");
        var content = $"action-v2|{Type}|{CommandLine}|{string.Join(",", inputFingerprints)}|deps:{string.Join(",", dependencies)}|{string.Join(",", Environment.OrderBy(e => e.Key).Select(e => $"{e.Key}={e.Value}"))}";
        ActionDigest = calculator.ComputeDigest(content);
        return ActionDigest.Value;
    }

    /// <summary>
    /// Commits content fingerprints only after this action succeeds. Keeping the
    /// previous state after a failure or cancellation guarantees the next build
    /// will retry the action.
    /// </summary>
    public void CommitIncrementalInputState()
    {
        foreach (var input in Inputs.Where(input => input.PendingContentState != null))
        {
            lock (IncrementalStateLock)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(input.Path)!);
                File.WriteAllText(input.Path, input.PendingContentState!);
            }
        }
    }

    /// <summary>
    /// Commits generic content state and then refreshes any action-specific state.
    /// </summary>
    public async Task CommitIncrementalInputStateAsync(CancellationToken ct = default)
    {
        CommitIncrementalInputState();
        if (SuccessfulExecutionCallback != null)
        {
            await SuccessfulExecutionCallback(ct);
        }
    }
    
    public override string ToString() => $"[{Type}] {Description}";
}

/// <summary>
/// Represents a file in the build system.
/// </summary>
public sealed class FileItem
{
    /// <summary>
    /// Whether a restored output needs execute permission on Unix hosts.
    /// </summary>
    public bool IsExecutable { get; init; }

    public required string Path { get; init; }
    public ContentDigest? Digest { get; set; }
    public DateTimeOffset? LastModified { get; set; }
    public long Size { get; set; }

    /// <summary>
    /// Whether content-based change detection found that this input differs from
    /// the state recorded by the previous build. This makes content authoritative
    /// even when a file's timestamp was preserved or has insufficient resolution.
    /// </summary>
    public bool ForceOutOfDate { get; init; }

    /// <summary>
    /// Whether this synthetic content-state input should be excluded from timestamp
    /// comparisons. Its content comparison, rather than its write time, determines
    /// freshness.
    /// </summary>
    public bool IgnoreTimestamp { get; init; }

    /// <summary>
    /// Content state to persist after the owning action succeeds.
    /// </summary>
    public string? PendingContentState { get; init; }
    
    public bool Exists => File.Exists(Path);
}

/// <summary>
/// Result of executing a single action.
/// </summary>
public sealed class ActionResult
{
    public required BuildAction Action { get; init; }
    public required bool Success { get; init; }
    public required TimeSpan Duration { get; init; }
    public string StandardOutput { get; init; } = "";
    public string StandardError { get; init; } = "";
    public int ExitCode { get; init; }
    public bool WasCached { get; init; } = false;
    public bool WasRemote { get; init; } = false;
    public string? RemoteAgentId { get; init; }
}
