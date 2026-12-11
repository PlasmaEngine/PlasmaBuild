using System.Net;
using Grpc.Core;
using Grpc.Net.Client;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.Protos;
using ProtoAction = PlasmaBuild.Distributed.Protos.Action;
using ProtoActionResult = PlasmaBuild.Distributed.Protos.ActionResult;
using ProtoOperationState = PlasmaBuild.Distributed.Protos.OperationState;

namespace PlasmaBuild.Distributed;

/// <summary>
/// Coordinator adapter restricted to the local machine. Build commands and
/// environment values can never be sent to a non-loopback address.
/// </summary>
public sealed class LoopbackCoordinatorClient : IPlasmaBuildCoordinator, IDisposable
{
    private readonly GrpcChannel _channel;
    private readonly PlasmaBuildCoordinator.PlasmaBuildCoordinatorClient _client;
    private readonly ContentAddressableStorage.ContentAddressableStorageClient _contentClient;
    private readonly Sha256DigestCalculator _digestCalculator = new();

    public LoopbackCoordinatorClient(string address)
    {
        var normalized = address.Contains("://", StringComparison.Ordinal) ? address : $"http://{address}";
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) || !IsLoopback(uri.Host))
            throw new ArgumentException("Local coordinator builds require a loopback address.", nameof(address));
        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            uri = new UriBuilder(uri) { Host = IPAddress.Loopback.ToString() }.Uri;
        _channel = GrpcChannel.ForAddress(uri, new GrpcChannelOptions
        {
            MaxReceiveMessageSize = 256 * 1024 * 1024,
            MaxSendMessageSize = 256 * 1024 * 1024
        });
        _client = new PlasmaBuildCoordinator.PlasmaBuildCoordinatorClient(_channel);
        _contentClient = new ContentAddressableStorage.ContentAddressableStorageClient(_channel);
    }

    public event EventHandler<OperationStatusChangedEventArgs>? OperationStatusChanged;

    public async Task<OperationHandle> ExecuteAsync(BuildAction action, CancellationToken ct = default)
    {
        var digest = action.ActionDigest ?? new ContentDigest(action.Id, action.CommandLine.Length);
        var command = new Command { WorkingDirectory = action.WorkingDirectory };
        command.Arguments.AddRange(OperatingSystem.IsWindows()
            ? ["cmd.exe", "/D", "/S", "/C", action.CommandLine]
            : ["/bin/sh", "-c", action.CommandLine]);
        command.EnvironmentVariables.AddRange(action.Environment.Select(pair => new EnvironmentVariable
        {
            Name = pair.Key,
            Value = pair.Value
        }));
        command.OutputFiles.AddRange(action.Outputs.Select(output => output.Path));

        var request = new ExecuteRequest
        {
            InstanceName = Environment.MachineName,
            Action = new ProtoAction
            {
                CommandDigest = ToProtoDigest(digest),
                InputRootDigest = new Digest(),
                TimeoutSeconds = Math.Max(30, (long)action.EstimatedDuration.TotalSeconds * 20)
            },
            Command = command
        };
        request.Action.OutputFiles.AddRange(action.Outputs.Select(output => output.Path));

        using var call = _client.Execute(request, cancellationToken: ct);
        if (!await call.ResponseStream.MoveNext(ct))
            throw new RpcException(new Status(StatusCode.Unavailable, "Local coordinator did not accept the operation."));
        var status = call.ResponseStream.Current;
        return new OperationHandle
        {
            OperationName = status.Name,
            ActionDigest = digest,
            State = ToCoreState(status.State)
        };
    }

    public async Task<RemoteActionResult> WaitForCompletionAsync(OperationHandle handle, CancellationToken ct = default)
    {
        using var call = _client.WaitExecution(new WaitExecutionRequest { OperationName = handle.OperationName }, cancellationToken: ct);
        while (await call.ResponseStream.MoveNext(ct))
        {
            var status = call.ResponseStream.Current;
            var oldState = handle.State;
            handle.State = ToCoreState(status.State);
            if (oldState != handle.State)
                OperationStatusChanged?.Invoke(this, new OperationStatusChangedEventArgs
                {
                    OperationName = handle.OperationName,
                    OldState = oldState,
                    NewState = handle.State
                });
            if (status.Done) return ToRemoteResult(status.Result, status.State);
        }
        throw new RpcException(new Status(StatusCode.Unavailable, "Local coordinator stopped reporting operation status."));
    }

    public async Task<RemoteActionResult?> GetCachedResultAsync(
        ContentDigest actionDigest,
        IReadOnlyList<string>? expectedOutputs = null,
        CancellationToken ct = default)
    {
        try
        {
            var result = await _client.GetActionResultAsync(new GetActionResultRequest
            {
                InstanceName = Environment.MachineName,
                ActionDigest = ToProtoDigest(actionDigest)
            }, cancellationToken: ct);
            if (expectedOutputs == null || expectedOutputs.Count == 0) return null;
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var expected = expectedOutputs.Select(Path.GetFullPath).ToHashSet(comparer);
            var cachedPaths = result.OutputFiles.Select(output => Path.GetFullPath(output.Path)).ToHashSet(comparer);
            if (!expected.SetEquals(cachedPaths)) return null;

            foreach (var output in result.OutputFiles)
            {
                var response = await _contentClient.BatchReadBlobsAsync(new BatchReadBlobsRequest
                {
                    InstanceName = Environment.MachineName,
                    Digests = { output.Digest }
                }, cancellationToken: ct);
                var blob = response.Responses.SingleOrDefault();
                if (blob == null || blob.StatusCode != 0) return null;

                var bytes = blob.Data.Memory;
                var actual = _digestCalculator.ComputeDigest(bytes.Span);
                if (!string.Equals(actual.Hash, output.Digest.Hash, StringComparison.OrdinalIgnoreCase) ||
                    actual.Size != output.Digest.SizeBytes)
                    return null;

                var destination = Path.GetFullPath(output.Path);
                var directory = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                var temporary = destination + $".{Guid.NewGuid():N}.pb-cache";
                await File.WriteAllBytesAsync(temporary, bytes.ToArray(), ct);
                File.Move(temporary, destination, overwrite: true);
                if (output.IsExecutable && !OperatingSystem.IsWindows())
                {
                    var mode = File.GetUnixFileMode(destination);
                    File.SetUnixFileMode(destination, mode | UnixFileMode.UserExecute);
                }
            }
            return ToRemoteResult(result, ProtoOperationState.Completed);
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.NotFound) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public async Task<CoordinatorStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var status = await _client.GetStatusAsync(new GetStatusRequest(), cancellationToken: ct);
        return new CoordinatorStatus
        {
            RegisteredAgents = status.RegisteredAgents,
            ActiveAgents = status.ActiveAgents,
            QueuedOperations = status.QueuedOperations,
            ExecutingOperations = status.ExecutingOperations,
            CompletedOperations = status.CompletedOperations,
            FailedOperations = status.FailedOperations,
            CacheHits = status.CacheHits,
            CacheMisses = status.CacheMisses,
            ActionCacheEntries = status.ActionCacheEntries,
            CasBlobs = status.CasBlobs,
            CasSizeBytes = status.CasSizeBytes,
            Agents = status.Agents.Select(agent => new AgentInfo
            {
                AgentId = agent.AgentId,
                IsActive = agent.IsActive,
                LastHeartbeat = DateTimeOffset.FromUnixTimeMilliseconds(agent.LastHeartbeat),
                Capabilities = new AgentCapabilities
                {
                    OperatingSystem = agent.Platform?.Properties.GetValueOrDefault("os") ?? "Unknown",
                    Architecture = agent.Platform?.Properties.GetValueOrDefault("arch") ?? "Unknown",
                    MaxConcurrentActions = agent.Capabilities?.MaxConcurrentActions ?? 1,
                    CpuCores = agent.Capabilities?.CpuCores ?? 0,
                    SupportedToolchains = agent.Capabilities?.SupportedToolchains.ToArray() ?? []
                },
                Status = new AgentRuntimeStatus
                {
                    ActiveActions = agent.Status?.ActiveActions ?? 0,
                    QueuedActions = agent.Status?.QueuedActions ?? 0,
                    CpuUsage = agent.Status?.CpuUsage ?? 0,
                    AvailableMemoryBytes = agent.Status?.AvailableMemoryBytes ?? 0,
                    CacheSizeBytes = agent.Status?.CacheSizeBytes ?? 0
                }
            }).ToList()
        };
    }

    public void Dispose() => _channel.Dispose();

    private static bool IsLoopback(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);

    private static Digest ToProtoDigest(ContentDigest digest) => new() { Hash = digest.Hash, SizeBytes = digest.Size };

    private static OperationState ToCoreState(ProtoOperationState state) => state switch
    {
        ProtoOperationState.Queued => OperationState.Queued,
        ProtoOperationState.Executing => OperationState.Executing,
        ProtoOperationState.Completed => OperationState.Completed,
        ProtoOperationState.Failed => OperationState.Failed,
        ProtoOperationState.Cancelled => OperationState.Cancelled,
        _ => OperationState.Unknown
    };

    private static RemoteActionResult ToRemoteResult(ProtoActionResult result, ProtoOperationState state)
    {
        var metadata = result.ExecutionMetadata;
        return new RemoteActionResult
        {
            Success = state == ProtoOperationState.Completed && result.ExitCode == 0,
            ExitCode = result.ExitCode,
            StandardOutput = result.StdoutRaw.ToStringUtf8(),
            StandardError = result.StderrRaw.ToStringUtf8(),
            OutputFiles = result.OutputFiles.Select(file => new RemoteOutputFile
            {
                Path = file.Path,
                IsExecutable = file.IsExecutable,
                Digest = new ContentDigest(file.Digest?.Hash ?? string.Empty, file.Digest?.SizeBytes ?? 0)
            }).ToList(),
            Metadata = metadata == null ? null : new RemoteExecutionMetadata
            {
                WorkerId = metadata.WorkerId,
                QueuedAt = FromUnixMilliseconds(metadata.QueuedTimestamp),
                ExecutionStartedAt = metadata.ExecutionStartTimestamp == 0 ? null : FromUnixMilliseconds(metadata.ExecutionStartTimestamp),
                ExecutionCompletedAt = metadata.ExecutionCompletedTimestamp == 0 ? null : FromUnixMilliseconds(metadata.ExecutionCompletedTimestamp)
            }
        };
    }

    private static DateTimeOffset FromUnixMilliseconds(long value) =>
        value <= 0 ? DateTimeOffset.UtcNow : DateTimeOffset.FromUnixTimeMilliseconds(value);
}
