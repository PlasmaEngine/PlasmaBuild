// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Encodings.Web;
using System.Text.Json;
using PlasmaBuild.Core.Graph;

namespace PlasmaBuild.CLI.Reporting;

/// <summary>
/// An executed action placed on the trace timeline.
/// </summary>
/// <param name="Action">The action.</param>
/// <param name="ProcessId">Trace process: one per target.</param>
/// <param name="Slot">Worker slot the action ran in (1-based); the trace thread.</param>
/// <param name="Start">Start, relative to the build start.</param>
/// <param name="End">End, relative to the build start.</param>
/// <param name="Result">The action's result, when it completed.</param>
internal sealed record TracedAction(BuildAction Action, int ProcessId, int Slot, TimeSpan Start, TimeSpan End, ActionResult? Result);

/// <summary>
/// A target's build on the trace timeline.
/// </summary>
internal sealed record TracedTarget(string Name, int ProcessId, TimeSpan Start, TimeSpan End, string Status);

/// <summary>
/// The contents of a build trace.
/// </summary>
internal sealed record ChromeTrace(
    DateTimeOffset StartedAt,
    IReadOnlyList<(int ProcessId, string Name)> Processes,
    IReadOnlyList<TracedTarget> Targets,
    IReadOnlyList<TracedAction> Actions);

/// <summary>
/// Writes build traces in the Chrome trace-event format, which chrome://tracing, Perfetto and Speedscope open.
/// Each target is a process, each worker slot a thread, and each action a complete (<c>X</c>) event whose
/// arguments carry the action's metadata.
/// </summary>
internal static class ChromeTraceWriter
{
    /// <summary>
    /// Thread that holds the target-wide span of each process.
    /// </summary>
    public const int TargetThreadId = 0;

    public static void Write(string path, ChromeTrace trace)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        using (var stream = File.Create(temporary))
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            WriteDocument(writer, trace);
        }

        File.Move(temporary, path, overwrite: true);
    }

    internal static void WriteDocument(Utf8JsonWriter writer, ChromeTrace trace)
    {
        writer.WriteStartObject();
        writer.WriteString("displayTimeUnit", "ms");
        writer.WriteStartObject("otherData");
        writer.WriteString("generator", "PlasmaBuild");
        writer.WriteString("startedAt", trace.StartedAt.ToString("O"));
        writer.WriteEndObject();
        writer.WriteStartArray("traceEvents");

        foreach (var (processId, name) in trace.Processes)
        {
            WriteMetadata(writer, "process_name", processId, null, name);
            WriteMetadata(writer, "process_sort_index", processId, null, sortIndex: processId);
            WriteMetadata(writer, "thread_name", processId, TargetThreadId, "Target");
            foreach (var slot in trace.Actions.Where(action => action.ProcessId == processId).Select(action => action.Slot).Distinct().Order())
            {
                WriteMetadata(writer, "thread_name", processId, slot, $"Worker {slot}");
            }
        }

        foreach (var target in trace.Targets)
        {
            writer.WriteStartObject();
            writer.WriteString("name", target.Name);
            writer.WriteString("cat", "target");
            writer.WriteString("ph", "X");
            writer.WriteNumber("ts", Microseconds(target.Start));
            writer.WriteNumber("dur", Math.Max(0, Microseconds(target.End - target.Start)));
            writer.WriteNumber("pid", target.ProcessId);
            writer.WriteNumber("tid", TargetThreadId);
            writer.WriteStartObject("args");
            writer.WriteString("status", target.Status);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        foreach (var traced in trace.Actions.OrderBy(action => action.Start))
        {
            var action = traced.Action;
            writer.WriteStartObject();
            writer.WriteString("name", action.Description);
            writer.WriteString("cat", action.Type.ToString());
            writer.WriteString("ph", "X");
            writer.WriteNumber("ts", Microseconds(traced.Start));
            writer.WriteNumber("dur", Math.Max(0, Microseconds(traced.End - traced.Start)));
            writer.WriteNumber("pid", traced.ProcessId);
            writer.WriteNumber("tid", traced.Slot);
            writer.WriteStartObject("args");
            writer.WriteString("id", action.Id);
            writer.WriteString("type", action.Type.ToString());
            if (action.ModuleName != null) writer.WriteString("module", action.ModuleName);
            if (action.Inputs.FirstOrDefault(input => !input.IgnoreTimestamp) is { } input) writer.WriteString("input", input.Path);
            writer.WriteStartArray("outputs");
            foreach (var output in action.Outputs) writer.WriteStringValue(output.Path);
            writer.WriteEndArray();
            if (traced.Result is { } result)
            {
                writer.WriteBoolean("success", result.Success);
                writer.WriteNumber("exitCode", result.ExitCode);
                writer.WriteBoolean("cached", result.WasCached);
                writer.WriteBoolean("remote", result.WasRemote);
                if (result.RemoteAgentId != null) writer.WriteString("agent", result.RemoteAgentId);
                writer.WriteNumber("durationMs", result.Duration.TotalMilliseconds);
            }

            writer.WriteString("command", action.CommandLine);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteMetadata(Utf8JsonWriter writer, string name, int processId, int? threadId, string? value = null, int? sortIndex = null)
    {
        writer.WriteStartObject();
        writer.WriteString("name", name);
        writer.WriteString("ph", "M");
        writer.WriteNumber("pid", processId);
        if (threadId != null) writer.WriteNumber("tid", threadId.Value);
        writer.WriteStartObject("args");
        if (value != null) writer.WriteString("name", value);
        if (sortIndex != null) writer.WriteNumber("sort_index", sortIndex.Value);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static long Microseconds(TimeSpan time) => (long)Math.Round(time.TotalMicroseconds);
}
