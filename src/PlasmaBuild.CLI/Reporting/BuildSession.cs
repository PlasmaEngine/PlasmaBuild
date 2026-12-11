// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace PlasmaBuild.CLI.Reporting;

/// <summary>
/// What a build session records and reports besides the normal build output.
/// </summary>
public sealed class BuildSessionOptions
{
    /// <summary>
    /// Command name reported in the result file.
    /// </summary>
    public string Command { get; init; } = "build";

    /// <summary>
    /// Writes a JSON build result to this file.
    /// </summary>
    public string? ResultJsonPath { get; init; }

    /// <summary>
    /// Writes a Chrome trace-event file to this path.
    /// </summary>
    public string? TracePath { get; init; }

    /// <summary>
    /// Lists the actions that would run, with reasons, instead of running them.
    /// </summary>
    public bool DryRun { get; init; }

    /// <summary>
    /// In a dry run, reports every action as forced (the build was asked to clean first).
    /// </summary>
    public bool Force { get; init; }

    /// <summary>
    /// Suppresses the build output and prints why actions are out of date. Implies <see cref="DryRun"/>.
    /// </summary>
    public bool Explain { get; init; }

    /// <summary>
    /// With <see cref="Explain"/>: only actions that involve this file.
    /// </summary>
    public string? ExplainFile { get; init; }

    /// <summary>
    /// With <see cref="Explain"/>: also lists actions that are up to date.
    /// </summary>
    public bool IncludeUpToDate { get; init; }

    /// <summary>
    /// Emits a final <c>buildResult</c> event with <c>--emit-events</c>.
    /// </summary>
    public bool EmitEvents { get; init; }

    /// <summary>
    /// Writes diagnostics in Visual Studio format.
    /// </summary>
    public bool VisualStudioDiagnostics { get; init; }

    /// <summary>
    /// Output verbosity; defaults to the invocation's global option.
    /// </summary>
    public OutputVerbosity Verbosity { get; init; } = CliOutput.Verbosity;
}

/// <summary>
/// Observes one build: target and action results, timings and errors. It wraps the build's executor and target
/// callbacks, prints compiler warnings and the final failure summary, and writes the result file, the trace and
/// the final <c>buildResult</c> event.
/// </summary>
public sealed class BuildSession
{
    private const string EventPrefix = "@@PB_EVENT@@";
    private static readonly AsyncLocal<BuildSession?> CurrentSession = new();
    private static readonly AsyncLocal<TargetRecord?> CurrentTarget = new();

    private readonly BuildSessionOptions _options;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DateTimeOffset _startedAt = DateTimeOffset.Now;
    private readonly ConcurrentDictionary<string, TargetRecord> _targets = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<BuildAction, ActionTiming> _timings = new();
    private readonly List<CompilerDiagnostic> _errors = [];
    private readonly List<CompilerDiagnostic> _warnings = [];
    private readonly HashSet<string> _warningKeys = [];
    private readonly SortedSet<int> _freeSlots = [];
    private readonly object _lock = new();
    private IReadOnlyList<TargetRules> _buildOrder = [];
    private BuildContext? _context;
    private int _nextSlot = 1;
    private IAnsiConsole _console = AnsiConsole.Console;
    private TextWriter _out = Console.Out;

    private BuildSession(BuildSessionOptions options)
    {
        _options = options;
    }

    /// <summary>
    /// The session of the build running in this asynchronous flow, or null.
    /// </summary>
    public static BuildSession? Current => CurrentSession.Value;

    internal BuildSessionOptions Options => _options;

    internal bool DryRun => _options.DryRun || _options.Explain;

    internal TimeSpan Elapsed => _clock.Elapsed;

    /// <summary>
    /// Runs <paramref name="build"/> as a session: records it, then prints and writes the reports.
    /// Returns the build's exit code, or 1 when a requested report could not be written.
    /// </summary>
    public static async Task<int> RunAsync(BuildSessionOptions options, Func<Task<int>> build)
    {
        var session = new BuildSession(options);
        CurrentSession.Value = session;
        var restoreOutput = session.RedirectBuildOutput();
        int exitCode;
        try
        {
            exitCode = await build();
        }
        catch (Exception exception)
        {
            // Still write the reports, then let the CLI's exception handler print the failure.
            session.RecordError("PB1006", Program.GetActionableException(exception).Message);
            restoreOutput();
            session.Complete(1);
            throw;
        }

        restoreOutput();
        return session.Complete(exitCode);
    }

    /// <summary>
    /// Wraps the executor so the session sees every action, and records the order targets build in.
    /// Returns <paramref name="executor"/> unchanged outside a session.
    /// </summary>
    public static IExecutor Attach(IExecutor executor, IReadOnlyList<TargetRules> buildOrder, BuildContext context)
    {
        if (Current is not { } session)
        {
            return executor;
        }

        session._buildOrder = buildOrder;
        session._context = context;
        foreach (var target in buildOrder)
        {
            session.GetTarget(target);
        }

        return new ReportingExecutor(executor, session);
    }

    /// <summary>
    /// Builds one target inside the session, recording its status and timing. Outside a session it just runs
    /// <paramref name="build"/>.
    /// </summary>
    public static async Task<int> TrackTargetAsync(TargetRules target, Func<Task<int>> build)
    {
        if (Current is not { } session)
        {
            return await build();
        }

        var record = session.GetTarget(target);
        record.Start = session.Elapsed;
        CurrentTarget.Value = record;
        var exitCode = 1;
        try
        {
            exitCode = await build();
            return exitCode;
        }
        finally
        {
            record.End = session.Elapsed;
            record.ExitCode = exitCode;
            session.AfterTarget(record);
        }
    }

    /// <summary>
    /// Records an error reported by PlasmaBuild itself, such as an invalid option or a rule failure.
    /// </summary>
    public void RecordError(string code, string message)
    {
        lock (_lock)
        {
            _errors.Add(new CompilerDiagnostic(DiagnosticSeverity.Error, null, null, null, code, message) { Origin = "PlasmaBuild" });
        }
    }

    internal TargetRecord CurrentTargetRecord(ActionGraph graph)
    {
        if (CurrentTarget.Value is { } record)
        {
            return record;
        }

        // Without target tracking, name the target after the action-ID prefix ("Target:action_000001").
        var id = graph.Actions.FirstOrDefault()?.Id ?? "";
        var separator = id.LastIndexOf(':');
        var name = separator > 0 ? id[..separator] : "Build";
        return _targets.GetOrAdd(name, key => new TargetRecord(key, null, NextTargetIndex()));
    }

    internal void ActionStarted(BuildAction action)
    {
        int slot;
        lock (_lock)
        {
            slot = _freeSlots.Count > 0 ? _freeSlots.Min : _nextSlot++;
            _freeSlots.Remove(slot);
        }

        _timings[action] = new ActionTiming(Elapsed, slot);
        if (_options.Verbosity == OutputVerbosity.Verbose)
        {
            if (_options.VisualStudioDiagnostics)
            {
                _out.WriteLine($"PlasmaBuild: {action.CommandLine}");
            }
            else
            {
                _console.MarkupLine($"[grey]{action.CommandLine.EscapeMarkup()}[/]");
            }
        }
    }

    internal void ActionCompleted(BuildAction action, ActionResult result)
    {
        var end = Elapsed;
        var timing = _timings.TryGetValue(action, out var started)
            ? started
            : new ActionTiming(end - result.Duration, 0);
        _timings[action] = timing with { End = end, Result = result };
        if (timing.Slot > 0)
        {
            lock (_lock)
            {
                _freeSlots.Add(timing.Slot);
            }
        }
    }

    private TargetRecord GetTarget(TargetRules target) =>
        _targets.GetOrAdd(target.Name, name => new TargetRecord(name, target, NextTargetIndex()));

    private int NextTargetIndex()
    {
        lock (_lock)
        {
            return _targets.Count + 1;
        }
    }

    /// <summary>
    /// In quiet and explain modes the normal build output is suppressed; the session prints errors and its own
    /// summary instead. JSON event lines still pass so <c>--emit-events</c> keeps working.
    /// </summary>
    private Action RedirectBuildOutput()
    {
        _console = AnsiConsole.Console;
        _out = Console.Out;
        if (_options.Verbosity != OutputVerbosity.Quiet && !_options.Explain)
        {
            if (!_options.DryRun)
            {
                return () => { };
            }

            // A dry run executes nothing, so the build's own summary table would report a misleading success.
            var original = _console;
            AnsiConsole.Console = new FilteringConsole(original, renderable => renderable is not Table);
            return () => AnsiConsole.Console = original;
        }

        var console = _console;
        var output = _out;
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(TextWriter.Null)
        });
        Console.SetOut(new PrefixLineFilterWriter(output, EventPrefix));
        return () =>
        {
            Console.Out.Flush();
            Console.SetOut(output);
            AnsiConsole.Console = console;
        };
    }

    private void AfterTarget(TargetRecord record)
    {
        if (record.Result is { } result)
        {
            foreach (var actionResult in result.ActionResults)
            {
                var diagnostics = CompilerDiagnosticParser.Parse(actionResult.StandardOutput)
                    .Concat(CompilerDiagnosticParser.Parse(actionResult.StandardError))
                    .ToList();
                var newWarnings = new List<CompilerDiagnostic>();
                lock (_lock)
                {
                    foreach (var warning in diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning))
                    {
                        if (_warningKeys.Add(warning.DeduplicationKey))
                        {
                            _warnings.Add(warning);
                            newWarnings.Add(warning);
                        }
                    }

                    if (!actionResult.Success)
                    {
                        var errors = diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList();
                        _errors.AddRange(errors.Count > 0
                            ? errors
                            : [new CompilerDiagnostic(DiagnosticSeverity.Error, null, null, null, "PB0001",
                                $"{actionResult.Action.Description} failed with exit code {actionResult.ExitCode}") { Origin = "PlasmaBuild" }]);
                        record.FailedActions.Add(actionResult);
                    }
                }

                // A failed action's whole output is already printed; warnings of successful actions were dropped before.
                if (actionResult.Success && _options.Verbosity != OutputVerbosity.Quiet && !_options.Explain)
                {
                    PrintWarnings(newWarnings);
                }
            }
        }

        if (_options.DryRun && !_options.Explain && record.Plan != null)
        {
            PrintPlan(record, includeUpToDate: false, file: null);
        }
    }

    private void PrintWarnings(IReadOnlyList<CompilerDiagnostic> warnings)
    {
        foreach (var warning in warnings)
        {
            if (_options.VisualStudioDiagnostics)
            {
                _out.WriteLine(warning.RawLine?.Trim() ?? warning.ToString());
            }
            else
            {
                _console.MarkupLine($"[yellow]{warning.ToString().EscapeMarkup()}[/]");
            }
        }
    }

    private void PrintPlan(TargetRecord record, bool includeUpToDate, string? file)
    {
        var plan = record.Plan!;
        var projectRoot = Environment.CurrentDirectory;
        var selected = plan
            .Where(item => file == null || ActionGraphPlan.Involves(item.Action, file))
            .Where(item => includeUpToDate || file != null || item.WillRun)
            .ToList();
        var willRun = plan.Count(item => item.WillRun);
        var heading = _options.Explain ? record.Name : $"Dry run for {record.Name}";
        _console.MarkupLine($"[bold]{heading.EscapeMarkup()}[/]: {willRun} of {plan.Count} action(s) would run");
        if (file != null && selected.Count == 0)
        {
            _console.MarkupLine($"  [dim]no action reads or produces {file.EscapeMarkup()}[/]");
        }

        foreach (var item in selected)
        {
            if (item.Reason == null)
            {
                _console.MarkupLine($"  [green]ok[/]   {item.Action.Description.EscapeMarkup()} [dim](up to date)[/]");
                continue;
            }

            _console.MarkupLine($"  [yellow]run[/]  {item.Action.Description.EscapeMarkup()}");
            _console.MarkupLine($"        {item.Reason.Describe(projectRoot).EscapeMarkup()}");
            if (item.Detail != null)
            {
                _console.MarkupLine($"        [dim]{OutOfDateReasonPath(item.Detail, projectRoot).EscapeMarkup()}[/]");
            }

            if (_options.Verbosity == OutputVerbosity.Verbose && item.WillRun)
            {
                _console.MarkupLine($"        [grey]{item.Action.CommandLine.EscapeMarkup()}[/]");
            }
        }
    }

    private static string OutOfDateReasonPath(string detail, string projectRoot)
    {
        var separator = detail.IndexOf(": ", StringComparison.Ordinal);
        if (separator < 0)
        {
            return detail;
        }

        var path = detail[(separator + 2)..];
        if (!Path.IsPathFullyQualified(path))
        {
            return detail;
        }

        var relative = Path.GetRelativePath(projectRoot, path);
        return relative.StartsWith("..", StringComparison.Ordinal) ? detail : $"{detail[..separator]}: {relative}";
    }

    private int Complete(int exitCode)
    {
        if (_options.Explain)
        {
            foreach (var record in OrderedTargets().Where(record => record.Plan != null))
            {
                PrintPlan(record, _options.IncludeUpToDate, _options.ExplainFile);
            }
        }
        else if (_options.DryRun && exitCode == 0)
        {
            var plans = OrderedTargets().Where(record => record.Plan != null).SelectMany(record => record.Plan!).ToList();
            _console.MarkupLine($"[bold]Dry run:[/] {plans.Count(item => item.WillRun)} of {plans.Count} action(s) would run; nothing was executed.");
        }

        if (_options.Verbosity == OutputVerbosity.Quiet || _options.Explain)
        {
            PrintCollectedErrors();
        }

        if (_options.Verbosity == OutputVerbosity.Quiet && !_options.Explain)
        {
            PrintQuietSummary(exitCode);
        }
        else if (exitCode != 0 && !_options.VisualStudioDiagnostics && !_options.Explain)
        {
            // The one terminal failure line, printed after every in-flight target has finished, so tools that wait
            // for a summary line see it only once the process is about to exit.
            _console.MarkupLine($"[red]BUILD FAILED[/] ({ErrorCount()} error(s), {_warnings.Count} warning(s), {Elapsed.TotalSeconds:F2}s)");
        }

        if (_options.ResultJsonPath != null && !TryWrite(_options.ResultJsonPath, "build result", path => BuildResultWriter.Write(path, CreateResult(exitCode))))
        {
            exitCode = exitCode == 0 ? 1 : exitCode;
        }

        if (_options.TracePath != null && !TryWrite(_options.TracePath, "trace", path => ChromeTraceWriter.Write(path, CreateTrace())))
        {
            exitCode = exitCode == 0 ? 1 : exitCode;
        }

        if (_options.EmitEvents)
        {
            var result = CreateResult(exitCode);
            _out.WriteLine($"{EventPrefix}{JsonSerializer.Serialize(new { eventType = "buildResult", result }, BuildResultWriter.JsonOptions)}");
        }

        _out.Flush();
        return exitCode;
    }

    private int ErrorCount()
    {
        lock (_lock)
        {
            return _errors.Count;
        }
    }

    private void PrintCollectedErrors()
    {
        List<CompilerDiagnostic> errors;
        lock (_lock)
        {
            errors = [.. _errors];
        }

        foreach (var error in errors)
        {
            // Visual Studio format already wrote PlasmaBuild errors to stderr; tool errors went to the suppressed stdout.
            if (_options.VisualStudioDiagnostics)
            {
                if (error.Origin != "PlasmaBuild")
                {
                    _out.WriteLine(error.RawLine?.Trim() ?? error.ToString());
                }
            }
            else
            {
                _console.MarkupLine($"[red]{error.ToString().EscapeMarkup()}[/]");
            }
        }
    }

    private void PrintQuietSummary(int exitCode)
    {
        var counts = CreateCounts();
        var status = exitCode == 0 ? (DryRun ? "DRY RUN" : "SUCCESS") : "BUILD FAILED";
        var summary = $"{status}: {RootTargetName() ?? "build"} - {counts.TotalActions} action(s), {counts.Executed} executed, " +
            $"{counts.Skipped} up to date, {counts.Failed} failed, {counts.Errors} error(s), {counts.Warnings} warning(s), " +
            $"{Elapsed.TotalSeconds:F2}s";
        if (_options.VisualStudioDiagnostics)
        {
            _out.WriteLine($"PlasmaBuild: {summary}");
        }
        else
        {
            _console.MarkupLine(exitCode == 0 ? $"[green]{summary.EscapeMarkup()}[/]" : $"[red]{summary.EscapeMarkup()}[/]");
        }
    }

    private bool TryWrite(string path, string description, Action<string> write)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            write(fullPath);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            var message = $"Could not write the {description} to '{path}': {exception.Message}";
            if (_options.VisualStudioDiagnostics)
            {
                Console.Error.WriteLine($"PlasmaBuild: error PB1013: {message}");
            }
            else
            {
                _console.MarkupLine($"[red]Error:[/] {message.EscapeMarkup()}");
            }

            return false;
        }
    }

    private IEnumerable<TargetRecord> OrderedTargets() => _targets.Values.OrderBy(record => record.Index);

    private string? RootTargetName() => _buildOrder.Count > 0 ? _buildOrder[^1].Name : OrderedTargets().LastOrDefault()?.Name;

    private BuildCounts CreateCounts()
    {
        var results = OrderedTargets().Select(record => record.Result).OfType<BuildResult>().ToList();
        var actionResults = results.SelectMany(result => result.ActionResults).ToList();
        lock (_lock)
        {
            return new BuildCounts(
                TotalActions: results.Sum(result => result.TotalActions),
                Executed: actionResults.Count(result => result.Success && !result.WasCached),
                Failed: results.Sum(result => result.FailedActions),
                Skipped: results.Sum(result => result.SkippedActions),
                Cached: results.Sum(result => result.CachedActions),
                Compiled: actionResults.Count(result => result.Success && result.Action.Type is ActionType.Compile or ActionType.GeneratePCH),
                Linked: actionResults.Count(result => result.Success && result.Action.Type is ActionType.Link or ActionType.Archive),
                WouldRun: OrderedTargets().Where(record => record.Plan != null).Sum(record => record.Plan!.Count(item => item.WillRun)),
                Errors: _errors.Count,
                Warnings: _warnings.Count);
        }
    }

    private BuildResultDocument CreateResult(int exitCode)
    {
        var projectRoot = Environment.CurrentDirectory;
        var targets = OrderedTargets().ToList();
        var root = _buildOrder.Count > 0 ? _buildOrder[^1] : targets.LastOrDefault()?.Rules;
        List<DiagnosticDocument> errors;
        List<DiagnosticDocument> warnings;
        lock (_lock)
        {
            errors = _errors.Select(DiagnosticDocument.From).ToList();
            warnings = _warnings.Select(DiagnosticDocument.From).ToList();
        }

        var targetDocuments = targets.Select(record => record.ToDocument()).ToList();
        return new BuildResultDocument(
            SchemaVersion: 1,
            Command: _options.Command,
            Success: exitCode == 0,
            ExitCode: exitCode,
            DryRun: DryRun,
            Target: root?.Name,
            Platform: _context?.Platform.ToString(),
            Architecture: _context?.Architecture.ToString(),
            Configuration: _context?.Configuration.ToString(),
            ProjectDirectory: projectRoot,
            StartedAt: _startedAt,
            DurationMs: Elapsed.TotalMilliseconds,
            Counts: CreateCounts(),
            Targets: targetDocuments,
            Outputs: targetDocuments.SelectMany(target => target.Outputs).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Errors: errors,
            Warnings: warnings,
            PlannedActions: DryRun
                ? targets.Where(record => record.Plan != null)
                    .SelectMany(record => record.Plan!.Where(item => item.WillRun).Select(item => new PlannedActionDocument(
                        record.Name,
                        item.Action.Description,
                        item.Action.Type.ToString(),
                        item.Action.ModuleName,
                        item.Reason!.Kind.ToString(),
                        item.Reason.Describe(projectRoot),
                        item.Detail,
                        item.Action.CommandLine)))
                    .ToList()
                : null);
    }

    private ChromeTrace CreateTrace()
    {
        var targets = OrderedTargets().ToList();
        var pids = targets.ToDictionary(record => record, record => record.Index);
        var actionTargets = targets
            .Where(record => record.Graph != null)
            .SelectMany(record => record.Graph!.Actions.Select(action => (action, record)))
            .ToDictionary(pair => pair.action, pair => pair.record);
        var actions = _timings
            .Where(pair => pair.Value.End != null)
            .Select(pair => new TracedAction(
                pair.Key,
                actionTargets.TryGetValue(pair.Key, out var record) ? pids[record] : 0,
                pair.Value.Slot,
                pair.Value.Start,
                pair.Value.End!.Value,
                pair.Value.Result))
            .ToList();
        var spans = targets
            .Where(record => record.Start != null && record.End != null)
            .Select(record => new TracedTarget(record.Name, record.Index, record.Start!.Value, record.End!.Value, record.Status))
            .ToList();
        return new ChromeTrace(_startedAt, targets.Select(record => (record.Index, record.Name)).ToList(), spans, actions);
    }
}

/// <summary>
/// What the session knows about one target.
/// </summary>
internal sealed class TargetRecord(string name, TargetRules? rules, int index)
{
    public string Name { get; } = name;
    public TargetRules? Rules { get; } = rules;
    public int Index { get; } = index;
    public TimeSpan? Start { get; set; }
    public TimeSpan? End { get; set; }
    public int? ExitCode { get; set; }
    public ActionGraph? Graph { get; set; }
    public BuildResult? Result { get; set; }
    public IReadOnlyList<PlannedAction>? Plan { get; set; }
    public List<ActionResult> FailedActions { get; } = [];

    public string Status => ExitCode switch
    {
        null => "notBuilt",
        not 0 => "failed",
        _ when Plan != null => Plan.Any(item => item.WillRun) ? "wouldRun" : "upToDate",
        _ when Result == null || Result.ActionResults.Count == 0 => "upToDate",
        _ => "succeeded"
    };

    public TargetResultDocument ToDocument()
    {
        // Final products: everything except object files, precompiled headers and their state.
        var outputs = Graph?.Actions
            .Where(action => action.Type is not (ActionType.Compile or ActionType.GeneratePCH))
            .SelectMany(action => action.Outputs.Select(output => Path.GetFullPath(output.Path)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];
        var actionResults = Result?.ActionResults ?? [];
        return new TargetResultDocument(
            Name,
            Status,
            Rules?.Type.ToString(),
            Start == null || End == null ? 0 : (End.Value - Start.Value).TotalMilliseconds,
            Result?.TotalActions ?? Graph?.Count ?? 0,
            actionResults.Count(result => result.Success && !result.WasCached),
            Result?.FailedActions ?? 0,
            Result?.SkippedActions ?? 0,
            Result?.CachedActions ?? 0,
            outputs,
            FailedActions.Select(result => new FailedActionDocument(
                result.Action.Description,
                result.Action.Type.ToString(),
                result.Action.ModuleName,
                result.ExitCode,
                result.Action.CommandLine,
                result.Duration.TotalMilliseconds)).ToList());
    }
}

internal sealed record ActionTiming(TimeSpan Start, int Slot)
{
    public TimeSpan? End { get; init; }
    public ActionResult? Result { get; init; }
}

/// <summary>
/// Console that drops the renderables a predicate rejects and forwards everything else.
/// </summary>
internal sealed class FilteringConsole(IAnsiConsole inner, Func<IRenderable, bool> accept) : IAnsiConsole
{
    public Profile Profile => inner.Profile;
    public IAnsiConsoleCursor Cursor => inner.Cursor;
    public IAnsiConsoleInput Input => inner.Input;
    public IExclusivityMode ExclusivityMode => inner.ExclusivityMode;
    public RenderPipeline Pipeline => inner.Pipeline;

    public void Clear(bool home) => inner.Clear(home);

    public void Write(IRenderable renderable)
    {
        if (accept(renderable))
        {
            inner.Write(renderable);
        }
    }
}

/// <summary>
/// Passes only lines that start with a prefix to the inner writer.
/// </summary>
internal sealed class PrefixLineFilterWriter(TextWriter inner, string prefix) : TextWriter
{
    private readonly System.Text.StringBuilder _line = new();
    private readonly object _lock = new();

    public override System.Text.Encoding Encoding => inner.Encoding;

    public override void Write(char value)
    {
        lock (_lock)
        {
            if (value == '\n')
            {
                EmitLine();
            }
            else
            {
                _line.Append(value);
            }
        }
    }

    public override void Write(string? value)
    {
        if (value == null)
        {
            return;
        }

        lock (_lock)
        {
            foreach (var character in value)
            {
                if (character == '\n')
                {
                    EmitLine();
                }
                else
                {
                    _line.Append(character);
                }
            }
        }
    }

    public override void WriteLine(string? value)
    {
        lock (_lock)
        {
            _line.Append(value);
            EmitLine();
        }
    }

    public override void Flush()
    {
        lock (_lock)
        {
            inner.Flush();
        }
    }

    private void EmitLine()
    {
        var line = _line.ToString().TrimEnd('\r');
        _line.Clear();
        if (line.StartsWith(prefix, StringComparison.Ordinal))
        {
            inner.WriteLine(line);
        }
    }
}
