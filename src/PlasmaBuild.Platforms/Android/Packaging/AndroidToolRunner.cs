// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using System.Text;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// Result of an Android tool run.
/// </summary>
/// <param name="ExitCode">Process exit code.</param>
/// <param name="Output">Standard output and error, in arrival order.</param>
public sealed record AndroidToolResult(int ExitCode, string Output);

/// <summary>
/// Runs the SDK and JDK tools for Android packaging and deployment. Replaced in tests.
/// </summary>
public interface IAndroidToolRunner
{
    /// <summary>
    /// Runs a tool and waits for it to exit. Cancelling kills the tool and throws
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    /// <param name="executable">Tool to run.</param>
    /// <param name="arguments">Arguments, unquoted.</param>
    /// <param name="workingDirectory">Working directory.</param>
    /// <param name="environment">Extra environment variables for the tool.</param>
    /// <param name="onLine">Receives each output line as it arrives; null to only capture.</param>
    /// <param name="ct">Cancellation.</param>
    Task<AndroidToolResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment = null,
        Action<string>? onLine = null,
        CancellationToken ct = default);
}

/// <summary>
/// Runs tools as child processes.
/// </summary>
public sealed class AndroidProcessRunner : IAndroidToolRunner
{
    /// <inheritdoc />
    public async Task<AndroidToolResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment = null,
        Action<string>? onLine = null,
        CancellationToken ct = default)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in environment ?? new Dictionary<string, string>())
        {
            startInfo.Environment[key] = value;
        }

        var output = new StringBuilder();
        var sync = new object();
        void Receive(string? line)
        {
            if (line == null)
            {
                return;
            }

            lock (sync)
            {
                output.AppendLine(line);
                onLine?.Invoke(line);
            }
        }

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, e) => Receive(e.Data);
        process.ErrorDataReceived += (_, e) => Receive(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            throw;
        }

        // Flush the asynchronous output handlers.
        process.WaitForExit();
        lock (sync)
        {
            return new AndroidToolResult(process.ExitCode, output.ToString());
        }
    }
}
