// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using System.Text;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Executors;

/// <summary>
/// Describes how to start a process for a build action.
/// </summary>
public sealed class ProcessLaunch
{
    /// <summary>
    /// Executable to start.
    /// </summary>
    public required string FileName { get; init; }

    /// <summary>
    /// Argument string passed to the process unchanged. Used for <c>cmd.exe</c>, which parses its
    /// command line itself; null when <see cref="Arguments"/> is used.
    /// </summary>
    public string? RawArguments { get; init; }

    /// <summary>
    /// Arguments passed to the process as individual values; the runtime quotes them as needed.
    /// </summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>
    /// Working directory of the process.
    /// </summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>
    /// Environment variables added to, or replacing, the inherited environment.
    /// </summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Whether the process is a command shell that interprets a command line.
    /// </summary>
    public bool UsesShell { get; init; }
}

/// <summary>
/// Exit code and captured output of a finished process.
/// </summary>
public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError, TimeSpan Duration);

/// <summary>
/// Starts build processes, captures their output and kills the whole process tree when the build is cancelled.
/// </summary>
public static class ProcessRunner
{
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Creates a launch that runs <paramref name="commandLine"/> through the platform shell: <c>cmd.exe</c> on
    /// Windows and <c>/bin/sh</c> elsewhere. The command line reaches the shell unchanged.
    /// </summary>
    public static ProcessLaunch CreateShellLaunch(
        string commandLine,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        if (OperatingSystem.IsWindows())
        {
            // /S strips exactly the outer quotes, so quotes inside the command are kept as written.
            // /D skips AutoRun commands from the registry, which must not leak into build steps.
            return new ProcessLaunch
            {
                FileName = "cmd.exe",
                RawArguments = $"/D /S /C \"{commandLine}\"",
                WorkingDirectory = workingDirectory,
                Environment = environment ?? new Dictionary<string, string>(),
                UsesShell = true
            };
        }

        // Passed as a separate argument, the command needs no quoting or escaping: /bin/sh receives it as
        // written. Re-quoting it in double quotes let the outer layer mangle backslashes and quotes.
        return new ProcessLaunch
        {
            FileName = "/bin/sh",
            Arguments = ["-c", commandLine],
            WorkingDirectory = workingDirectory,
            Environment = environment ?? new Dictionary<string, string>(),
            UsesShell = true
        };
    }

    /// <summary>
    /// Creates the launch for a process action. Compile, PCH, link and archive commands that are a plain
    /// executable and arguments start the tool directly, which saves a shell process per action and keeps
    /// paths literal. Custom steps, and any command that needs shell syntax, run through the shell.
    /// </summary>
    public static ProcessLaunch CreateLaunch(BuildAction action)
    {
        if (action.Type is ActionType.Compile or ActionType.GeneratePCH or ActionType.Link or ActionType.Archive &&
            DirectCommandLine.TrySplit(action.CommandLine, out var executable, out var arguments))
        {
            return new ProcessLaunch
            {
                FileName = executable,
                Arguments = arguments,
                WorkingDirectory = action.WorkingDirectory,
                Environment = action.Environment
            };
        }

        return CreateShellLaunch(action.CommandLine, action.WorkingDirectory, action.Environment);
    }

    /// <summary>
    /// Runs a process to completion. When <paramref name="ct"/> is cancelled, the process and every process it
    /// started are killed before <see cref="OperationCanceledException"/> is thrown.
    /// </summary>
    public static async Task<ProcessResult> RunAsync(ProcessLaunch launch, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();
        var startInfo = new ProcessStartInfo
        {
            FileName = launch.FileName,
            WorkingDirectory = launch.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (launch.RawArguments != null)
        {
            startInfo.Arguments = launch.RawArguments;
        }
        else
        {
            foreach (var argument in launch.Arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        foreach (var (key, value) in launch.Environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Without this, cancelling the build would return while compilers and linkers keep running
            // and keep writing outputs.
            await KillProcessTreeAsync(process);
            throw;
        }

        stopwatch.Stop();
        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString(), stopwatch.Elapsed);
    }

    /// <summary>
    /// Executes a managed or process action locally and converts the outcome to an <see cref="ActionResult"/>.
    /// A non-zero exit code counts as success when the action sets <see cref="BuildAction.ContinueOnError"/>.
    /// </summary>
    public static async Task<ActionResult> RunActionAsync(BuildAction action, CancellationToken ct = default)
    {
        foreach (var output in action.Outputs)
        {
            var directory = Path.GetDirectoryName(output.Path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
        }

        if (action.ManagedAction != null)
        {
            var stopwatch = Stopwatch.StartNew();
            var managedResult = await action.ManagedAction(new BuildStepContext
            {
                WorkingDirectory = action.WorkingDirectory,
                Environment = action.Environment
            }, ct);
            stopwatch.Stop();

            return new ActionResult
            {
                Action = action,
                Success = managedResult.Success || action.ContinueOnError,
                Duration = stopwatch.Elapsed,
                StandardOutput = managedResult.StandardOutput,
                StandardError = managedResult.StandardError,
                ExitCode = managedResult.ExitCode
            };
        }

        var result = await RunAsync(CreateLaunch(action), ct);
        return new ActionResult
        {
            Action = action,
            Success = result.ExitCode == 0 || action.ContinueOnError,
            Duration = result.Duration,
            StandardOutput = result.StandardOutput,
            StandardError = result.StandardError,
            ExitCode = result.ExitCode
        };
    }

    private static async Task KillProcessTreeAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // The process exited between the check and the kill.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Access denied or already exiting; nothing more can be done.
        }

        try
        {
            using var timeout = new CancellationTokenSource(KillTimeout);
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // The process did not exit in time; do not block cancellation on it.
        }
    }
}
