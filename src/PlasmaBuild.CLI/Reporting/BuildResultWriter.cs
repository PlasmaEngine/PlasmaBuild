// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlasmaBuild.CLI.Reporting;

/// <summary>
/// Action counts of a build.
/// </summary>
/// <param name="TotalActions">Actions in all target graphs.</param>
/// <param name="Executed">Actions that ran and succeeded (not served from a cache).</param>
/// <param name="Failed">Actions that failed or could not run because a dependency failed.</param>
/// <param name="Skipped">Actions that were up to date.</param>
/// <param name="Cached">Actions served from a cache.</param>
/// <param name="Compiled">Successful compile and precompiled-header actions.</param>
/// <param name="Linked">Successful link and archive actions.</param>
/// <param name="WouldRun">In a dry run, actions that would run.</param>
/// <param name="Errors">Errors reported.</param>
/// <param name="Warnings">Distinct warnings reported.</param>
public sealed record BuildCounts(
    int TotalActions,
    int Executed,
    int Failed,
    int Skipped,
    int Cached,
    int Compiled,
    int Linked,
    int WouldRun,
    int Errors,
    int Warnings);

/// <summary>
/// The <c>--result-json</c> document (schema version 1).
/// </summary>
public sealed record BuildResultDocument(
    int SchemaVersion,
    string Command,
    bool Success,
    int ExitCode,
    bool DryRun,
    string? Target,
    string? Platform,
    string? Architecture,
    string? Configuration,
    string ProjectDirectory,
    DateTimeOffset StartedAt,
    double DurationMs,
    BuildCounts Counts,
    IReadOnlyList<TargetResultDocument> Targets,
    IReadOnlyList<string> Outputs,
    IReadOnlyList<DiagnosticDocument> Errors,
    IReadOnlyList<DiagnosticDocument> Warnings,
    IReadOnlyList<PlannedActionDocument>? PlannedActions);

/// <summary>
/// The result of one target. <see cref="Status"/> is <c>succeeded</c>, <c>upToDate</c>, <c>failed</c>,
/// <c>notBuilt</c> (not reached because the build stopped) or, in a dry run, <c>wouldRun</c>.
/// </summary>
public sealed record TargetResultDocument(
    string Name,
    string Status,
    string? Type,
    double DurationMs,
    int TotalActions,
    int Executed,
    int Failed,
    int Skipped,
    int Cached,
    IReadOnlyList<string> Outputs,
    IReadOnlyList<FailedActionDocument> FailedActions);

/// <summary>
/// An action that failed.
/// </summary>
public sealed record FailedActionDocument(
    string Description,
    string Type,
    string? Module,
    int ExitCode,
    string CommandLine,
    double DurationMs);

/// <summary>
/// An action a dry run would execute, and why.
/// </summary>
public sealed record PlannedActionDocument(
    string Target,
    string Description,
    string Type,
    string? Module,
    string Reason,
    string Explanation,
    string? Detail,
    string CommandLine);

/// <summary>
/// An error or warning.
/// </summary>
public sealed record DiagnosticDocument(
    string Severity,
    string? File,
    int? Line,
    int? Column,
    string? Code,
    string Message,
    string? Origin)
{
    public static DiagnosticDocument From(CompilerDiagnostic diagnostic) => new(
        diagnostic.Severity == DiagnosticSeverity.Error ? "error" : "warning",
        diagnostic.File,
        diagnostic.Line,
        diagnostic.Column,
        diagnostic.Code,
        diagnostic.Message,
        diagnostic.Origin);
}

/// <summary>
/// Writes <see cref="BuildResultDocument"/> files.
/// </summary>
public static class BuildResultWriter
{
    /// <summary>
    /// camelCase JSON, indented, without null-valued properties.
    /// </summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    private static readonly JsonSerializerOptions FileOptions = new(JsonOptions) { WriteIndented = true };

    /// <summary>
    /// Writes the document atomically, so a reader never sees a partial file.
    /// </summary>
    public static void Write(string path, BuildResultDocument document)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(document, FileOptions));
        File.Move(temporary, path, overwrite: true);
    }
}
