// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using Google.Protobuf;
using Grpc.Core;
using PlasmaBuild.Distributed.CAS;
using PlasmaBuild.Distributed.Protos;
using ProtoState = PlasmaBuild.Distributed.Protos.OperationState;

namespace PlasmaBuild.Distributed.Server;

/// <summary>
/// gRPC service implementation for the PlasmaBuildNet coordinator.
/// </summary>
public class PlasmaBuildCoordinatorService : PlasmaBuildCoordinator.PlasmaBuildCoordinatorBase
{
    private readonly CoordinatorState _state;
    private readonly LocalContentAddressableStorage _contentStorage;

    public PlasmaBuildCoordinatorService(
        CoordinatorState state,
        LocalContentAddressableStorage contentStorage)
    {
        _state = state;
        _contentStorage = contentStorage;
    }

    /// <summary>
    /// Gets the current coordinator status including agent counts and cache statistics.
    /// </summary>
    public override async Task<Protos.CoordinatorStatus> GetStatus(GetStatusRequest request, ServerCallContext context)
    {
        var stats = _state.GetStats();
        var storage = await _contentStorage.GetStatisticsAsync(context.CancellationToken);

        var status = new Protos.CoordinatorStatus
        {
            RegisteredAgents = stats.RegisteredAgents,
            ActiveAgents = stats.ActiveAgents,
            QueuedOperations = stats.QueuedOperations,
            ExecutingOperations = stats.ExecutingOperations,
            CompletedOperations = stats.CompletedOperations,
            FailedOperations = stats.FailedOperations,
            CacheHits = stats.CacheHits,
            CacheMisses = stats.CacheMisses,
            Version = _state.Version,
            StartTimestamp = new DateTimeOffset(_state.StartTime).ToUnixTimeMilliseconds(),
            ActionCacheEntries = _state.ActionCacheEntries,
            CasBlobs = storage.TotalBlobs,
            CasSizeBytes = storage.TotalSizeBytes
        };

        // Add agent info
        foreach (var agent in _state.GetAgents())
        {
            status.Agents.Add(new Protos.AgentInfo
            {
                AgentId = agent.AgentId,
                Platform = new Platform { Properties = { { "os", agent.Platform }, { "arch", agent.Architecture } } },
                IsActive = agent.IsActive,
                LastHeartbeat = new DateTimeOffset(agent.LastHeartbeat).ToUnixTimeMilliseconds(),
                Capabilities = agent.Capabilities,
                Status = new AgentStatus
                {
                    ActiveActions = agent.CurrentJobs,
                    QueuedActions = agent.QueuedJobs,
                    CpuUsage = agent.CpuUsage,
                    AvailableMemoryBytes = agent.AvailableMemoryBytes,
                    CacheSizeBytes = agent.CacheSizeBytes
                }
            });
        }

        return status;
    }

    /// <summary>
    /// Executes an action by queueing it and streaming operation status updates until completion.
    /// </summary>
    public override async Task Execute(ExecuteRequest request, IServerStreamWriter<OperationStatus> responseStream, ServerCallContext context)
    {
        var operationId = Guid.NewGuid().ToString("N")[..16];

        _state.QueueOperation(operationId, request.InstanceName, request.Action, request.Command);

        // Send queued status
        await responseStream.WriteAsync(new OperationStatus
        {
            Name = operationId,
            Done = false,
            State = ProtoState.Queued
        });

        // Wait for completion or cancellation. A client may switch to the
        // dedicated WaitExecution stream after receiving the operation name.
        try
        {
            while (!context.CancellationToken.IsCancellationRequested)
            {
                var opStatus = _state.GetOperationStatus(operationId);
                if (opStatus == null) break;

                await responseStream.WriteAsync(opStatus);

                if (opStatus.Done)
                {
                    break;
                }

                await Task.Delay(100, context.CancellationToken);
            }
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Streams status for an operation that was submitted previously.
    /// </summary>
    public override async Task WaitExecution(
        WaitExecutionRequest request,
        IServerStreamWriter<OperationStatus> responseStream,
        ServerCallContext context)
    {
        try
        {
            while (!context.CancellationToken.IsCancellationRequested)
            {
                var status = _state.GetOperationStatus(request.OperationName);
                if (status == null)
                {
                    throw new RpcException(new Status(StatusCode.NotFound, "Operation not found"));
                }

                await responseStream.WriteAsync(status);
                if (status.Done)
                {
                    return;
                }

                await Task.Delay(100, context.CancellationToken);
            }
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
        }
    }

    public override Task<ListOperationsResponse> ListOperations(
        ListOperationsRequest request,
        ServerCallContext context)
    {
        var response = new ListOperationsResponse();
        response.Operations.AddRange(_state.GetOperations(request.IncludeCompleted, request.Limit));
        return Task.FromResult(response);
    }

    public override Task<CancelOperationResponse> CancelOperation(
        CancelOperationRequest request,
        ServerCallContext context)
    {
        var cancelled = _state.CancelOperation(request.OperationName);
        return Task.FromResult(new CancelOperationResponse
        {
            Cancelled = cancelled,
            Message = cancelled ? "Operation cancelled" : "Operation is missing or already complete"
        });
    }

    /// <summary>
    /// Retrieves a cached ActionResult for a given action digest.
    /// Throws NotFound if the action result is not present in the cache.
    /// </summary>
    public override async Task<ActionResult> GetActionResult(GetActionResultRequest request, ServerCallContext context)
    {
        var result = _state.PeekCachedResult(request.ActionDigest);
        if (result == null)
        {
            _state.RecordCacheMiss();
            throw new RpcException(new Status(StatusCode.NotFound, "Action result not found"));
        }

        foreach (var output in result.OutputFiles)
        {
            if (output.Digest == null ||
                string.IsNullOrWhiteSpace(output.Digest.Hash) ||
                !await _contentStorage.ContainsAsync(
                    new PlasmaBuild.Core.Interfaces.ContentDigest(output.Digest.Hash, output.Digest.SizeBytes),
                    context.CancellationToken))
            {
                _state.RemoveCachedResult(request.ActionDigest);
                _state.RecordCacheMiss();
                throw new RpcException(new Status(StatusCode.NotFound, "Cached output content is unavailable"));
            }
        }

        if (result.OutputFiles.Count == 0)
        {
            _state.RemoveCachedResult(request.ActionDigest);
            _state.RecordCacheMiss();
            throw new RpcException(new Status(StatusCode.NotFound, "Cached action has no restorable outputs"));
        }

        _state.RecordCacheHit();
        return result;
    }

    /// <summary>
    /// Updates the action result cache with the provided ActionResult for the specified digest.
    /// </summary>
    public override Task<UpdateActionResultResponse> UpdateActionResult(UpdateActionResultRequest request, ServerCallContext context)
    {
        _state.CacheResult(request.ActionDigest, request.ActionResult);
        return Task.FromResult(new UpdateActionResultResponse());
    }
}

/// <summary>
/// gRPC service for agent registration and task dequeuing.
/// </summary>
public class PlasmaBuildAgentService : PlasmaBuildAgent.PlasmaBuildAgentBase
{
    private readonly CoordinatorState _state;

    public PlasmaBuildAgentService(CoordinatorState state)
    {
        _state = state;
    }

    /// <summary>
    /// Registers an agent with the coordinator and returns an assigned ID.
    /// </summary>
    public override Task<RegisterResponse> Register(RegisterRequest request, ServerCallContext context)
    {
        var agentId = _state.RegisterAgent(request);

        return Task.FromResult(new RegisterResponse
        {
            Success = true,
            AssignedId = agentId,
            Message = "Agent registered successfully"
        });
    }

    /// <summary>
    /// Handles heartbeat updates from agents and updates their current job count.
    /// </summary>
    public override Task<HeartbeatResponse> Heartbeat(HeartbeatRequest request, ServerCallContext context)
    {
        _state.UpdateAgentHeartbeat(request.AgentId, request.Status);

        var response = new HeartbeatResponse
        {
            Acknowledged = true
        };
        response.CancelOperations.AddRange(_state.GetCancellationRequests(request.AgentId));
        return Task.FromResult(response);
    }

    /// <summary>
    /// Dequeues the next operation for an agent, or returns an empty operation if none available.
    /// </summary>
    public override Task<QueuedOperation> DequeueOperation(DequeueOperationRequest request, ServerCallContext context)
    {
        var operation = _state.DequeueOperation(request.AgentId);

        if (operation == null)
        {
            return Task.FromResult(new QueuedOperation());
        }

        return Task.FromResult(new QueuedOperation
        {
            OperationName = operation.OperationId,
            Action = operation.Action,
            Command = operation.Command,
            ActionDigest = operation.ActionDigest ?? new Digest()
        });
    }

    /// <summary>
    /// Receives an operation result from an agent and marks the operation as complete.
    /// </summary>
    public override Task<ReportResultResponse> ReportResult(ReportResultRequest request, ServerCallContext context)
    {
        _state.CompleteOperation(request.OperationName, request.Result, request.Success);

        return Task.FromResult(new ReportResultResponse { Acknowledged = true });
    }

    /// <summary>
    /// Unregisters an agent from the coordinator.
    /// </summary>
    public override Task<UnregisterResponse> Unregister(UnregisterRequest request, ServerCallContext context)
    {
        _state.UnregisterAgent(request.AgentId);

        return Task.FromResult(new UnregisterResponse { Success = true });
    }

    public override Task<DisconnectAgentResponse> Disconnect(
        DisconnectAgentRequest request,
        ServerCallContext context)
    {
        var disconnected = _state.UnregisterAgent(request.AgentId);
        return Task.FromResult(new DisconnectAgentResponse { Disconnected = disconnected });
    }
}

/// <summary>
/// Shared state for the coordinator.
/// </summary>
public class CoordinatorState
{
    private readonly ConcurrentDictionary<string, AgentRegistration> _agents = new();
    private readonly ConcurrentDictionary<string, QueuedOperationInfo> _operations = new();
    private readonly ConcurrentDictionary<string, ActionResult> _actionCache = new();
    private readonly ConcurrentQueue<QueuedOperationInfo> _operationQueue = new();
    private readonly string? _actionCacheDirectory;

    private long _completedOperations;
    private long _failedOperations;
    private long _cacheHits;
    private long _cacheMisses;

    public DateTime StartTime { get; } = DateTime.UtcNow;
    public string Version { get; } = "1.0.0";
    public int ActionCacheEntries => _actionCache.Count;

    public event EventHandler? StateChanged;

    public CoordinatorState(string? actionCacheDirectory = null)
    {
        _actionCacheDirectory = string.IsNullOrWhiteSpace(actionCacheDirectory)
            ? null
            : Path.GetFullPath(actionCacheDirectory);
        if (_actionCacheDirectory != null)
        {
            Directory.CreateDirectory(_actionCacheDirectory);
            LoadCachedResults();
        }
    }

    /// <summary>
    /// Gets coordinator statistics such as registered agents and cache metrics.
    /// </summary>
    public CoordinatorStats GetStats()
    {
        var activeAgents = _agents.Values.Count(a =>
            (DateTime.UtcNow - a.LastHeartbeat).TotalSeconds < 30);

        var cacheHits = _cacheHits;
        var cacheMisses = _cacheMisses;

        return new CoordinatorStats
        {
            RegisteredAgents = _agents.Count,
            ActiveAgents = activeAgents,
            QueuedOperations = _operationQueue.Count,
            ExecutingOperations = _operations.Values.Count(o => o.State == ProtoState.Executing),
            CompletedOperations = _completedOperations,
            FailedOperations = _failedOperations,
            CacheHits = cacheHits,
            CacheMisses = cacheMisses,
            CacheHitRate = cacheHits + cacheMisses > 0 ? (double)cacheHits / (cacheHits + cacheMisses) : 0
        };
    }

    public IReadOnlyList<AgentRegistration> GetAgents() => _agents.Values.ToList();

    public IReadOnlyList<AgentInfoDto> GetAgentInfoList()
    {
        return _agents.Values.Select(a => new AgentInfoDto
        {
            AgentId = a.AgentId,
            Name = a.Name,
            Platform = a.Platform,
            Architecture = a.Architecture,
            MaxConcurrency = a.MaxConcurrency,
            CurrentJobs = a.CurrentJobs,
            IsActive = a.IsActive,
            LastHeartbeat = a.LastHeartbeat,
            ActionsCompleted = a.ActionsCompleted,
            Uptime = DateTime.UtcNow - a.RegisteredAt
        }).ToList();
    }

    public IReadOnlyList<QueuedOperationInfo> GetActiveOperations() =>
        _operations.Values.Where(o => o.State is ProtoState.Queued or ProtoState.Executing).ToList();

    /// <summary>
    /// Registers a new agent and returns the assigned agent identifier.
    /// </summary>
    public string RegisterAgent(RegisterRequest request)
    {
        var agentId = request.AgentId ?? Guid.NewGuid().ToString("N")[..12];

        var platformOs = "Unknown";
        var platformArch = "Unknown";
        if (request.Capabilities?.Platform?.Properties != null)
        {
            request.Capabilities.Platform.Properties.TryGetValue("os", out platformOs);
            request.Capabilities.Platform.Properties.TryGetValue("arch", out platformArch);
        }

        var registration = new AgentRegistration
        {
            AgentId = agentId,
            Name = $"Agent-{agentId[..6]}",
            Platform = platformOs ?? "Unknown",
            Architecture = platformArch ?? "Unknown",
            MaxConcurrency = request.Capabilities?.MaxConcurrentActions ?? 4,
            CurrentJobs = 0,
            RegisteredAt = DateTime.UtcNow,
            LastHeartbeat = DateTime.UtcNow,
            ActionsCompleted = 0
        };

        registration.Capabilities = request.Capabilities ?? new Protos.AgentCapabilities();

        _agents[agentId] = registration;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return agentId;
    }

    public bool UnregisterAgent(string agentId)
    {
        var removed = _agents.TryRemove(agentId, out _);
        if (removed)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        return removed;
    }

    public void UpdateAgentHeartbeat(string agentId, AgentStatus? status)
    {
        if (_agents.TryGetValue(agentId, out var agent))
        {
            agent.LastHeartbeat = DateTime.UtcNow;
            agent.CurrentJobs = status?.ActiveActions ?? 0;
            agent.QueuedJobs = status?.QueuedActions ?? 0;
            agent.CpuUsage = status?.CpuUsage ?? 0;
            agent.AvailableMemoryBytes = status?.AvailableMemoryBytes ?? 0;
            agent.CacheSizeBytes = status?.CacheSizeBytes ?? 0;
        }
    }

    /// <summary>
    /// Queues an operation for execution and marks it as queued.
    /// </summary>
    public void QueueOperation(
        string operationId,
        string instanceName,
        Protos.Action action,
        Command? command = null)
    {
        var op = new QueuedOperationInfo
        {
            OperationId = operationId,
            InstanceName = instanceName,
            Action = action,
            Command = command ?? new Command(),
            ActionDigest = action.CommandDigest,
            QueuedAt = DateTime.UtcNow,
            State = ProtoState.Queued
        };

        _operations[operationId] = op;
        _operationQueue.Enqueue(op);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Dequeues the next available operation for the given agent, if any.
    /// </summary>
    public QueuedOperationInfo? DequeueOperation(string agentId)
    {
        if (!_agents.TryGetValue(agentId, out var agent) || !agent.IsActive)
        {
            return null;
        }

        var candidates = _operationQueue.Count;
        for (var index = 0; index < candidates; index++)
        {
            if (!_operationQueue.TryDequeue(out var op))
            {
                break;
            }

            if (op.State != ProtoState.Queued)
            {
                continue;
            }

            if (!MatchesPlatform(op.Action.Platform, agent.Capabilities.Platform))
            {
                _operationQueue.Enqueue(op);
                continue;
            }

            op.State = ProtoState.Executing;
            op.AssignedAgentId = agentId;
            op.StartedAt = DateTime.UtcNow;
            agent.CurrentJobs++;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return op;
        }
        return null;
    }

    /// <summary>
    /// Marks an operation as complete and records its result.
    /// </summary>
    public void CompleteOperation(string operationId, ActionResult result, bool success)
    {
        if (_operations.TryGetValue(operationId, out var op))
        {
            if (op.State == ProtoState.Cancelled)
            {
                return;
            }
            op.State = success ? ProtoState.Completed : ProtoState.Failed;
            op.CompletedAt = DateTime.UtcNow;
            op.Result = result;

            if (success)
            {
                Interlocked.Increment(ref _completedOperations);
            }
            else
            {
                Interlocked.Increment(ref _failedOperations);
            }

            if (_agents.TryGetValue(op.AssignedAgentId ?? "", out var agent))
            {
                agent.ActionsCompleted++;
                agent.CurrentJobs = Math.Max(0, agent.CurrentJobs - 1);
            }

            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets the status of a queued or executing operation, if present.
    /// </summary>
    public OperationStatus? GetOperationStatus(string operationId)
    {
        if (!_operations.TryGetValue(operationId, out var op))
            return null;

        return new OperationStatus
        {
            Name = operationId,
            Done = op.State is ProtoState.Completed or ProtoState.Failed or ProtoState.Cancelled,
            State = op.State,
            Result = op.Result,
            ErrorMessage = op.ErrorMessage ?? string.Empty
        };
    }

    public IReadOnlyList<OperationInfo> GetOperations(bool includeCompleted, int limit)
    {
        var query = _operations.Values.AsEnumerable();
        if (!includeCompleted)
        {
            query = query.Where(operation => operation.State is ProtoState.Queued or ProtoState.Executing);
        }

        return query
            .OrderByDescending(operation => operation.QueuedAt)
            .Take(limit <= 0 ? 100 : Math.Min(limit, 1000))
            .Select(operation => new OperationInfo
            {
                OperationName = operation.OperationId,
                InstanceName = operation.InstanceName,
                State = operation.State,
                AssignedAgentId = operation.AssignedAgentId ?? string.Empty,
                QueuedTimestamp = new DateTimeOffset(operation.QueuedAt).ToUnixTimeMilliseconds(),
                StartedTimestamp = operation.StartedAt.HasValue
                    ? new DateTimeOffset(operation.StartedAt.Value).ToUnixTimeMilliseconds()
                    : 0,
                CompletedTimestamp = operation.CompletedAt.HasValue
                    ? new DateTimeOffset(operation.CompletedAt.Value).ToUnixTimeMilliseconds()
                    : 0,
                ExitCode = operation.Result?.ExitCode ?? 0,
                ErrorMessage = operation.ErrorMessage ?? string.Empty,
                Platform = operation.Action.Platform ?? new Platform()
            })
            .ToList();
    }

    public bool CancelOperation(string operationId)
    {
        if (!_operations.TryGetValue(operationId, out var operation) ||
            operation.State is ProtoState.Completed or ProtoState.Failed or ProtoState.Cancelled)
        {
            return false;
        }

        operation.State = ProtoState.Cancelled;
        operation.CompletedAt = DateTime.UtcNow;
        operation.ErrorMessage = "Cancelled by user";
        if (_agents.TryGetValue(operation.AssignedAgentId ?? string.Empty, out var agent))
        {
            agent.CurrentJobs = Math.Max(0, agent.CurrentJobs - 1);
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public IReadOnlyList<string> GetCancellationRequests(string agentId)
    {
        return _operations.Values
            .Where(operation => operation.State == ProtoState.Cancelled && operation.AssignedAgentId == agentId)
            .Select(operation => operation.OperationId)
            .ToList();
    }

    private static bool MatchesPlatform(Platform? required, Platform? available)
    {
        if (required?.Properties == null || required.Properties.Count == 0)
        {
            return true;
        }

        if (available?.Properties == null)
        {
            return false;
        }

        foreach (var (key, value) in required.Properties)
        {
            if (!available.Properties.TryGetValue(key, out var availableValue) ||
                !string.Equals(value, availableValue, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Retrieves an action result from the result cache if present.
    /// </summary>
    public ActionResult? GetCachedResult(Digest actionDigest)
    {
        var result = PeekCachedResult(actionDigest);
        if (result != null)
        {
            RecordCacheHit();
            return result;
        }
        RecordCacheMiss();
        return null;
    }

    public ActionResult? PeekCachedResult(Digest actionDigest) =>
        _actionCache.GetValueOrDefault(CacheKey(actionDigest));

    public void RecordCacheHit() => Interlocked.Increment(ref _cacheHits);

    public void RecordCacheMiss() => Interlocked.Increment(ref _cacheMisses);

    /// <summary>
    /// Stores an action result in the result cache keyed by digest.
    /// </summary>
    public void CacheResult(Digest actionDigest, ActionResult result)
    {
        _actionCache[CacheKey(actionDigest)] = result;
        if (_actionCacheDirectory == null) return;
        try
        {
            var destination = CacheFilePath(actionDigest);
            var temporary = destination + $".{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(temporary, result.ToByteArray());
            File.Move(temporary, destination, overwrite: true);
        }
        catch
        {
            // A cache persistence failure must not fail a successful build action.
        }
    }

    public void RemoveCachedResult(Digest actionDigest)
    {
        _actionCache.TryRemove(CacheKey(actionDigest), out _);
        if (_actionCacheDirectory == null) return;
        try
        {
            var path = CacheFilePath(actionDigest);
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Missing/corrupt cache metadata can be discarded lazily.
        }
    }

    private void LoadCachedResults()
    {
        if (_actionCacheDirectory == null) return;
        foreach (var path in Directory.EnumerateFiles(_actionCacheDirectory, "*.pb"))
        {
            try
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var separator = name.LastIndexOf('_');
                if (separator <= 0) continue;
                var key = $"{name[..separator]}:{name[(separator + 1)..]}";
                _actionCache[key] = ActionResult.Parser.ParseFrom(File.ReadAllBytes(path));
            }
            catch
            {
                // Ignore stale cache metadata; a later miss will replace it.
            }
        }
    }

    private static string CacheKey(Digest digest) => $"{digest.Hash}:{digest.SizeBytes}";

    private string CacheFilePath(Digest digest) =>
        Path.Combine(_actionCacheDirectory!, $"{digest.Hash}_{digest.SizeBytes}.pb");
}

/// <summary>
/// Agent registration info.
/// </summary>
public class AgentRegistration
{
    public string AgentId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Platform { get; set; } = "";
    public string Architecture { get; set; } = "";
    public int MaxConcurrency { get; set; }
    public int CurrentJobs { get; set; }
    public DateTime RegisteredAt { get; set; }
    public DateTime LastHeartbeat { get; set; }
    public long ActionsCompleted { get; set; }
    public int QueuedJobs { get; set; }
    public double CpuUsage { get; set; }
    public long AvailableMemoryBytes { get; set; }
    public long CacheSizeBytes { get; set; }
    public Protos.AgentCapabilities Capabilities { get; set; } = new();

    public bool IsActive => (DateTime.UtcNow - LastHeartbeat).TotalSeconds < 30;
}

/// <summary>
/// DTO for agent info returned via API.
/// </summary>
public class AgentInfoDto
{
    public string AgentId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Platform { get; set; } = "";
    public string Architecture { get; set; } = "";
    public int MaxConcurrency { get; set; }
    public int CurrentJobs { get; set; }
    public bool IsActive { get; set; }
    public DateTime LastHeartbeat { get; set; }
    public long ActionsCompleted { get; set; }
    public TimeSpan Uptime { get; set; }
}

/// <summary>
/// Queued operation info.
/// </summary>
public class QueuedOperationInfo
{
    public string OperationId { get; set; } = "";
    public string InstanceName { get; set; } = "";
    public Protos.Action Action { get; set; } = new();
    public Command Command { get; set; } = new();
    public Digest? ActionDigest { get; set; }
    public DateTime QueuedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? AssignedAgentId { get; set; }
    public ProtoState State { get; set; }
    public ActionResult? Result { get; set; }
    public string? ErrorMessage { get; set; }
}

/// <summary>
/// Coordinator statistics.
/// </summary>
public class CoordinatorStats
{
    public int RegisteredAgents { get; set; }
    public int ActiveAgents { get; set; }
    public int QueuedOperations { get; set; }
    public int ExecutingOperations { get; set; }
    public long CompletedOperations { get; set; }
    public long FailedOperations { get; set; }
    public long CacheHits { get; set; }
    public long CacheMisses { get; set; }
    public double CacheHitRate { get; set; }
}
