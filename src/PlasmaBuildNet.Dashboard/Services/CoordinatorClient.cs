// PlasmaBuildNet Dashboard
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using Grpc.Net.Client;
using Microsoft.Extensions.Options;
using PlasmaBuild.Distributed.Protos;

namespace PlasmaBuildNet.Dashboard.Services;

/// <summary>
/// gRPC client for communicating with PlasmaBuildNet coordinator.
/// </summary>
public class CoordinatorClient : ICoordinatorClient, IDisposable
{
    private readonly PlasmaBuildNetOptions _options;
    private readonly ILogger<CoordinatorClient> _logger;
    private GrpcChannel? _channel;
    private PlasmaBuildCoordinator.PlasmaBuildCoordinatorClient? _client;
    private PlasmaBuildAgent.PlasmaBuildAgentClient? _agentClient;
    private bool _isConnected;
    private DateTime? _startTime;

    public CoordinatorClient(IOptions<PlasmaBuildNetOptions> options, ILogger<CoordinatorClient> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public bool IsConnected => _isConnected;

    private PlasmaBuildCoordinator.PlasmaBuildCoordinatorClient GetClient()
    {
        if (_client == null)
        {
            var address = $"http://{_options.CoordinatorHost}:{_options.CoordinatorPort}";
            _channel = GrpcChannel.ForAddress(address, new GrpcChannelOptions
            {
                HttpHandler = new SocketsHttpHandler
                {
                    EnableMultipleHttp2Connections = true,
                    KeepAlivePingDelay = TimeSpan.FromSeconds(60),
                    KeepAlivePingTimeout = TimeSpan.FromSeconds(30)
                }
            });
            _client = new PlasmaBuildCoordinator.PlasmaBuildCoordinatorClient(_channel);
            _agentClient = new PlasmaBuildAgent.PlasmaBuildAgentClient(_channel);
        }
        return _client;
    }

    public async Task<CoordinatorStatus> GetStatusAsync(CancellationToken ct = default)
    {
        try
        {
            var client = GetClient();
            var response = await client.GetStatusAsync(new GetStatusRequest(), cancellationToken: ct);

            _isConnected = true;
            _startTime = response.StartTimestamp > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(response.StartTimestamp).UtcDateTime
                : DateTime.UtcNow;

            return new CoordinatorStatus(
                IsRunning: true,
                Version: response.Version,
                StartTime: _startTime.Value,
                TotalAgents: response.RegisteredAgents,
                ActiveAgents: response.ActiveAgents,
                QueuedJobs: response.QueuedOperations,
                ActiveJobs: response.ExecutingOperations,
                TotalActionsProcessed: response.CompletedOperations + response.FailedOperations,
                TotalBytesTransferred: 0);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get coordinator status, using offline state");
            _isConnected = false;

            return new CoordinatorStatus(
                IsRunning: false,
                Version: "unknown",
                StartTime: DateTime.UtcNow,
                TotalAgents: 0,
                ActiveAgents: 0,
                QueuedJobs: 0,
                ActiveJobs: 0,
                TotalActionsProcessed: 0,
                TotalBytesTransferred: 0);
        }
    }

    public async Task<IReadOnlyList<AgentInfo>> GetAgentsAsync(CancellationToken ct = default)
    {
        try
        {
            var client = GetClient();
            var response = await client.GetStatusAsync(new GetStatusRequest(), cancellationToken: ct);

            _isConnected = true;

            var agents = new List<AgentInfo>();
            foreach (var agent in response.Agents)
            {
                var platform = "Unknown";
                var arch = "Unknown";
                if (agent.Platform?.Properties != null)
                {
                    agent.Platform.Properties.TryGetValue("os", out platform);
                    agent.Platform.Properties.TryGetValue("arch", out arch);
                }

                var state = agent.IsActive ? AgentState.Idle : AgentState.Offline;
                if (agent.Status?.ActiveActions > 0)
                {
                    state = AgentState.Busy;
                }

                agents.Add(new AgentInfo(
                    agent.AgentId,
                    $"Agent-{agent.AgentId[..Math.Min(6, agent.AgentId.Length)]}",
                    platform ?? "Unknown",
                    arch ?? "Unknown",
                    agent.Capabilities?.MaxConcurrentActions ?? 0,
                    agent.Status?.ActiveActions ?? 0,
                    state,
                    agent.LastHeartbeat > 0
                        ? DateTimeOffset.FromUnixTimeMilliseconds(agent.LastHeartbeat).UtcDateTime
                        : DateTime.MinValue,
                    0,
                    TimeSpan.Zero
                ));
            }

            return agents;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get agents");
            _isConnected = false;
            return [];
        }
    }

    public async Task<IReadOnlyList<BuildJobInfo>> GetActiveJobsAsync(CancellationToken ct = default)
    {
        try
        {
            var response = await GetClient().ListOperationsAsync(
                new ListOperationsRequest { IncludeCompleted = false, Limit = 500 },
                cancellationToken: ct);
            return response.Operations.Select(ToBuildJob).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get active jobs");
            return [];
        }
    }

    public async Task<IReadOnlyList<BuildHistoryEntry>> GetHistoryAsync(int count = 100, CancellationToken ct = default)
    {
        try
        {
            var response = await GetClient().ListOperationsAsync(
                new ListOperationsRequest { IncludeCompleted = true, Limit = Math.Clamp(count, 1, 1000) },
                cancellationToken: ct);
            return response.Operations
                .Where(operation => operation.State is OperationState.Completed or OperationState.Failed or OperationState.Cancelled)
                .Select(ToHistoryEntry)
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get history");
            return [];
        }
    }

    public async Task<CasStats> GetCasStatsAsync(CancellationToken ct = default)
    {
        try
        {
            var client = GetClient();
            var response = await client.GetStatusAsync(new GetStatusRequest(), cancellationToken: ct);

            _isConnected = true;

            var hits = response.CacheHits;
            var misses = response.CacheMisses;
            var total = hits + misses;
            var ratio = total > 0 ? (double)hits / total : 0;

            return new CasStats(
                TotalObjects: response.ActionCacheEntries,
                TotalSizeBytes: 0, // Would need CAS service call
                CacheHits: hits,
                CacheMisses: misses,
                HitRatio: ratio);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get CAS stats");
            _isConnected = false;
            return new CasStats(0, 0, 0, 0, 0);
        }
    }

    public async Task DisconnectAgentAsync(string agentId, CancellationToken ct = default)
    {
        GetClient();
        await _agentClient!.DisconnectAsync(
            new DisconnectAgentRequest { AgentId = agentId },
            cancellationToken: ct);
    }

    public async Task CancelJobAsync(string jobId, CancellationToken ct = default)
    {
        await GetClient().CancelOperationAsync(
            new CancelOperationRequest { OperationName = jobId },
            cancellationToken: ct);
    }

    public void Dispose()
    {
        _channel?.Dispose();
    }

    private static BuildJobInfo ToBuildJob(OperationInfo operation)
    {
        var platform = operation.Platform?.Properties.TryGetValue("os", out var os) == true ? os : "Any";
        var configuration = operation.Platform?.Properties.TryGetValue("configuration", out var config) == true
            ? config
            : "Default";
        var started = operation.StartedTimestamp > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(operation.StartedTimestamp).UtcDateTime
            : DateTimeOffset.FromUnixTimeMilliseconds(operation.QueuedTimestamp).UtcDateTime;
        return new BuildJobInfo(
            operation.OperationName,
            string.IsNullOrWhiteSpace(operation.InstanceName) ? "Default" : operation.InstanceName,
            platform,
            configuration,
            started,
            1,
            operation.State == OperationState.Completed ? 1 : 0,
            0,
            operation.State == OperationState.Failed ? 1 : 0,
            string.IsNullOrWhiteSpace(operation.AssignedAgentId) ? "Queued" : operation.AssignedAgentId);
    }

    private static BuildHistoryEntry ToHistoryEntry(OperationInfo operation)
    {
        var start = operation.StartedTimestamp > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(operation.StartedTimestamp).UtcDateTime
            : DateTimeOffset.FromUnixTimeMilliseconds(operation.QueuedTimestamp).UtcDateTime;
        var end = operation.CompletedTimestamp > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(operation.CompletedTimestamp).UtcDateTime
            : start;
        return new BuildHistoryEntry(
            operation.OperationName,
            string.IsNullOrWhiteSpace(operation.InstanceName) ? "Default" : operation.InstanceName,
            start,
            end,
            operation.State == OperationState.Completed && operation.ExitCode == 0,
            1,
            0,
            end - start);
    }
}
