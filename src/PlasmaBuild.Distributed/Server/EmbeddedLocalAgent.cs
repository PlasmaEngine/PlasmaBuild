using System.Diagnostics;
using System.Runtime.InteropServices;
using Google.Protobuf;
using Microsoft.Extensions.Hosting;
using PlasmaBuild.Distributed.CAS;
using PlasmaBuild.Distributed.Protos;
using ProtoAgentCapabilities = PlasmaBuild.Distributed.Protos.AgentCapabilities;

namespace PlasmaBuild.Distributed.Server;

/// <summary>
/// Executes coordinator operations on the coordinator machine. This is the
/// worker used by local mode; it shares the caller's filesystem and never
/// accepts work from a non-loopback build client.
/// </summary>
public sealed class EmbeddedLocalAgent : BackgroundService
{
    private readonly CoordinatorState _state;
    private readonly LocalContentAddressableStorage _contentStorage;
    private readonly string _agentId = $"local-{Environment.MachineName}";
    private readonly int _maxConcurrentActions = Math.Max(1, Environment.ProcessorCount);

    public EmbeddedLocalAgent(CoordinatorState state, LocalContentAddressableStorage contentStorage)
    {
        _state = state;
        _contentStorage = contentStorage;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _state.RegisterAgent(new RegisterRequest
        {
            AgentId = _agentId,
            Capabilities = new ProtoAgentCapabilities
            {
                Platform = new Platform
                {
                    Properties =
                    {
                        { "os", CurrentOperatingSystem() },
                        { "arch", RuntimeInformation.OSArchitecture.ToString() }
                    }
                },
                MaxConcurrentActions = _maxConcurrentActions,
                CpuCores = Environment.ProcessorCount,
                AvailableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
                SupportedToolchains = { "local" }
            }
        });

        try
        {
            var runningOperations = new List<Task>();
            var cpuSampler = new SystemCpuUsageSampler();
            var nextHeartbeat = DateTimeOffset.MinValue;
            var nextCacheSample = DateTimeOffset.MinValue;
            long cacheSizeBytes = 0;
            while (!stoppingToken.IsCancellationRequested)
            {
                for (var index = runningOperations.Count - 1; index >= 0; index--)
                {
                    if (!runningOperations[index].IsCompleted)
                    {
                        continue;
                    }

                    await runningOperations[index];
                    runningOperations.RemoveAt(index);
                }

                while (runningOperations.Count < _maxConcurrentActions)
                {
                    var operation = _state.DequeueOperation(_agentId);
                    if (operation == null)
                    {
                        break;
                    }

                    runningOperations.Add(ExecuteOperationAsync(operation, stoppingToken));
                }

                var now = DateTimeOffset.UtcNow;
                if (now >= nextCacheSample)
                {
                    cacheSizeBytes = (await _contentStorage.GetStatisticsAsync(stoppingToken)).TotalSizeBytes;
                    nextCacheSample = now.AddSeconds(5);
                }
                if (now >= nextHeartbeat)
                {
                    _state.UpdateAgentHeartbeat(_agentId, new AgentStatus
                    {
                        ActiveActions = runningOperations.Count,
                        QueuedActions = _state.GetStats().QueuedOperations,
                        CpuUsage = cpuSampler.Sample(),
                        AvailableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
                        CacheSizeBytes = cacheSizeBytes
                    });
                    nextHeartbeat = now.AddMilliseconds(500);
                }

                var refreshDelay = Task.Delay(75, stoppingToken);
                await Task.WhenAny(runningOperations.Append(refreshDelay));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            _state.UnregisterAgent(_agentId);
        }
    }

    private async Task ExecuteOperationAsync(QueuedOperationInfo operation, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var result = new ActionResult
        {
            ExitCode = -1,
            ExecutionMetadata = CreateMetadata(operation, started, null)
        };
        var success = false;

        try
        {
            if (operation.Command.Arguments.Count == 0)
                throw new InvalidOperationException("The queued operation has no executable command.");

            var startInfo = new ProcessStartInfo
            {
                FileName = operation.Command.Arguments[0],
                WorkingDirectory = string.IsNullOrWhiteSpace(operation.Command.WorkingDirectory)
                    ? Environment.CurrentDirectory
                    : operation.Command.WorkingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (OperatingSystem.IsWindows() &&
                string.Equals(startInfo.FileName, "cmd.exe", StringComparison.OrdinalIgnoreCase))
            {
                var commandIndex = operation.Command.Arguments
                    .Select((argument, index) => (argument, index))
                    .FirstOrDefault(item => string.Equals(item.argument, "/C", StringComparison.OrdinalIgnoreCase))
                    .index;
                if (commandIndex <= 0 || commandIndex + 1 >= operation.Command.Arguments.Count)
                    throw new InvalidOperationException("The queued Windows shell command is malformed.");
                startInfo.Arguments = $"/D /S /C \"{operation.Command.Arguments[commandIndex + 1]}\"";
            }
            else
            {
                foreach (var argument in operation.Command.Arguments.Skip(1)) startInfo.ArgumentList.Add(argument);
            }
            foreach (var variable in operation.Command.EnvironmentVariables) startInfo.Environment[variable.Name] = variable.Value;

            using var process = new Process { StartInfo = startInfo };
            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            try
            {
                await process.WaitForExitAsync(ct);
            }
            catch
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                throw;
            }

            var completed = DateTimeOffset.UtcNow;
            result = new ActionResult
            {
                ExitCode = process.ExitCode,
                StdoutRaw = ByteString.CopyFromUtf8(await stdout),
                StderrRaw = ByteString.CopyFromUtf8(await stderr),
                ExecutionMetadata = CreateMetadata(operation, started, completed)
            };
            success = process.ExitCode == 0;
            if (success)
            {
                await CaptureOutputsAsync(operation, result, ct);
            }
        }
        catch (Exception exception)
        {
            result = new ActionResult
            {
                ExitCode = -1,
                StderrRaw = ByteString.CopyFromUtf8(exception.Message),
                ExecutionMetadata = CreateMetadata(operation, started, DateTimeOffset.UtcNow)
            };
        }

        var declaredOutputs = operation.Action.OutputFiles.Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var cacheable = success &&
                        operation.ActionDigest != null &&
                        declaredOutputs > 0 &&
                        operation.Action.OutputDirectories.Count == 0 &&
                        result.OutputFiles.Count == declaredOutputs;
        if (cacheable) _state.CacheResult(operation.ActionDigest!, result);
        _state.CompleteOperation(operation.OperationId, result, success);
    }

    private async Task CaptureOutputsAsync(QueuedOperationInfo operation, ActionResult result, CancellationToken ct)
    {
        var workingDirectory = string.IsNullOrWhiteSpace(operation.Command.WorkingDirectory)
            ? Environment.CurrentDirectory
            : operation.Command.WorkingDirectory;
        foreach (var declaredPath in operation.Action.OutputFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var outputPath = Path.IsPathRooted(declaredPath)
                ? Path.GetFullPath(declaredPath)
                : Path.GetFullPath(declaredPath, workingDirectory);
            if (!File.Exists(outputPath)) continue;

            var digest = await _contentStorage.UploadFileAsync(outputPath, ct);
            result.OutputFiles.Add(new OutputFile
            {
                Path = outputPath,
                Digest = new Digest { Hash = digest.Hash, SizeBytes = digest.Size },
                IsExecutable = IsExecutable(outputPath)
            });
        }
    }

    private static bool IsExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
            return string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);
        try
        {
            var mode = File.GetUnixFileMode(path);
            return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch
        {
            return false;
        }
    }

    private ExecutionMetadata CreateMetadata(
        QueuedOperationInfo operation,
        DateTimeOffset started,
        DateTimeOffset? completed) => new()
    {
        WorkerId = _agentId,
        QueuedTimestamp = new DateTimeOffset(operation.QueuedAt).ToUnixTimeMilliseconds(),
        ExecutionStartTimestamp = started.ToUnixTimeMilliseconds(),
        ExecutionCompletedTimestamp = completed?.ToUnixTimeMilliseconds() ?? 0
    };

    private static string CurrentOperatingSystem() =>
        OperatingSystem.IsWindows() ? "Windows" :
        OperatingSystem.IsLinux() ? "Linux" :
        OperatingSystem.IsMacOS() ? "macOS" : "Unknown";
}
