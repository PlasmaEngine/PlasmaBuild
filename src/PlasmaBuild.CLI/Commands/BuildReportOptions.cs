// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.CommandLine.Parsing;
using PlasmaBuild.CLI.Reporting;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Reporting options shared by <c>build</c> and <c>rebuild</c>: <c>--result-json</c>, <c>--trace</c> and,
/// for <c>build</c>, <c>--dry-run</c>.
/// </summary>
internal sealed class BuildReportOptions
{
    private readonly Option<string?> _resultJson = new(
        "--result-json",
        "Write the build result as JSON to this file: success, exit code, per-target status, outputs, counts, durations, and parsed errors and warnings");

    private readonly Option<string?> _trace = new(
        "--trace",
        "Write a Chrome trace-event file of the build (open it in chrome://tracing or https://ui.perfetto.dev)");

    private readonly Option<bool>? _dryRun;

    private BuildReportOptions(bool includeDryRun)
    {
        if (includeDryRun)
        {
            _dryRun = new Option<bool>("--dry-run", "List the actions that would run, and why, without running anything");
        }
    }

    /// <summary>
    /// Adds the options to <paramref name="command"/>.
    /// </summary>
    public static BuildReportOptions AddTo(Command command, bool includeDryRun)
    {
        var options = new BuildReportOptions(includeDryRun);
        command.AddOption(options._resultJson);
        command.AddOption(options._trace);
        if (options._dryRun != null)
        {
            command.AddOption(options._dryRun);
        }

        return options;
    }

    /// <summary>
    /// Reads the options into session options. With <c>--dry-run</c>, <paramref name="clean"/> is not carried out:
    /// every action is reported as forced instead.
    /// </summary>
    public BuildSessionOptions CreateSessionOptions(
        ParseResult parse,
        string command,
        bool emitEvents,
        string diagnosticsFormat,
        bool clean = false)
    {
        var dryRun = _dryRun != null && parse.GetValueForOption(_dryRun);
        return new BuildSessionOptions
        {
            Command = command,
            ResultJsonPath = parse.GetValueForOption(_resultJson),
            TracePath = parse.GetValueForOption(_trace),
            DryRun = dryRun,
            Force = dryRun && clean,
            EmitEvents = emitEvents,
            VisualStudioDiagnostics = string.Equals(diagnosticsFormat, "visualstudio", StringComparison.OrdinalIgnoreCase)
        };
    }
}
