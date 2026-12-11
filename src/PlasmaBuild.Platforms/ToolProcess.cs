// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using System.Text;

namespace PlasmaBuild.Platforms;

/// <summary>
/// Runs SDK command-line tools for platform plugins (deploy, launch, packaging), streaming their output.
/// </summary>
public static class ToolProcess
{
    /// <summary>
    /// Result of a tool run.
    /// </summary>
    /// <param name="ExitCode">Process exit code.</param>
    /// <param name="Output">Combined standard output and error, in arrival order.</param>
    public sealed record Result(int ExitCode, string Output);

    /// <summary>
    /// Runs a tool and waits for it to exit.
    /// </summary>
    /// <param name="executable">Tool to run.</param>
    /// <param name="arguments">Command-line arguments, already quoted.</param>
    /// <param name="onLine">Receives each output line as it arrives; null to only capture.</param>
    /// <param name="environment">Extra environment variables for the tool.</param>
    /// <param name="workingDirectory">Working directory; null uses the current directory.</param>
    /// <param name="ct">Cancels the run and kills the tool.</param>
    public static async Task<Result> RunAsync(
        string executable,
        string arguments,
        Action<string>? onLine = null,
        IReadOnlyDictionary<string, string>? environment = null,
        string? workingDirectory = null,
        CancellationToken ct = default)
    {
        var startInfo = new ProcessStartInfo(executable, arguments)
        {
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        if (environment != null)
        {
            foreach (var (key, value) in environment)
            {
                startInfo.Environment[key] = value;
            }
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

        // Flush asynchronous output handlers.
        process.WaitForExit();
        lock (sync)
        {
            return new Result(process.ExitCode, output.ToString());
        }
    }

    /// <summary>
    /// Quotes an argument for a Windows command line when it contains spaces or quotes.
    /// </summary>
    public static string Quote(string argument) =>
        argument.Length > 0 && !argument.Any(c => char.IsWhiteSpace(c) || c == '"')
            ? argument
            : "\"" + argument.Replace("\"", "\\\"") + "\"";
}
