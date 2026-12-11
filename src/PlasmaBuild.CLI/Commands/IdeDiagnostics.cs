// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Output of <c>build --diagnostics-format</c>.
/// </summary>
internal enum DiagnosticsFormat
{
    /// <summary>
    /// Interactive console output with progress and a summary.
    /// </summary>
    Console,

    /// <summary>
    /// Plain lines for Visual Studio: compiler output of failed actions and MSBuild-style
    /// <c>PlasmaBuild: error CODE: message</c> lines.
    /// </summary>
    VisualStudio,

    /// <summary>
    /// Plain lines for clang-based IDEs such as Xcode: the compiler output of every action, so warnings of actions
    /// that succeed appear too, and <c>error: message</c> lines for errors PlasmaBuild reports itself.
    /// </summary>
    Clang
}

/// <summary>
/// Writes build diagnostics in the format an IDE parses into its issue list.
/// </summary>
internal static class IdeDiagnostics
{
    private static readonly AsyncLocal<DiagnosticsFormat> CurrentFormat = new();

    /// <summary>
    /// Format of the build running on this logical thread of execution.
    /// </summary>
    internal static DiagnosticsFormat Format
    {
        get => CurrentFormat.Value;
        set => CurrentFormat.Value = value;
    }

    /// <summary>
    /// Parses a <c>--diagnostics-format</c> value. Unknown values select the console format.
    /// </summary>
    internal static DiagnosticsFormat Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "visualstudio" or "msbuild" => DiagnosticsFormat.VisualStudio,
        "clang" or "xcode" => DiagnosticsFormat.Clang,
        _ => DiagnosticsFormat.Console
    };

    /// <summary>
    /// Formats an error PlasmaBuild reports itself, such as a missing target.
    /// </summary>
    internal static string FormatError(DiagnosticsFormat format, string code, string message) => format == DiagnosticsFormat.Clang
        ? $"error: {code}: {message}"
        : $"PlasmaBuild: error {code}: {message}";

    /// <summary>
    /// Formats a warning PlasmaBuild reports itself, such as an SDK older than it supports.
    /// </summary>
    internal static string FormatWarning(DiagnosticsFormat format, string code, string message) => format == DiagnosticsFormat.Clang
        ? $"warning: {code}: {message}"
        : $"PlasmaBuild: warning {code}: {message}";

    /// <summary>
    /// Writes the compiler and linker output of a build. Visual Studio gets the output of failed actions; clang-style
    /// IDEs get the output of every action. Each failed action ends with an error line naming it.
    /// </summary>
    internal static void WriteActionDiagnostics(DiagnosticsFormat format, BuildResult result, TextWriter output, TextWriter error)
    {
        var writesSuccessfulOutput = format == DiagnosticsFormat.Clang;
        foreach (var actionResult in result.ActionResults.Where(actionResult => writesSuccessfulOutput || !actionResult.Success))
        {
            WriteLines(actionResult.StandardOutput, output);
            WriteLines(actionResult.StandardError, error);

            if (!actionResult.Success)
            {
                error.WriteLine(FormatError(
                    format,
                    "PB0001",
                    $"{actionResult.Action.Description} failed with exit code {actionResult.ExitCode}"));
            }
        }
    }

    private static void WriteLines(string text, TextWriter writer)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            writer.WriteLine(line);
        }
    }
}
