// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Why an action must run.
/// </summary>
public enum OutOfDateReasonKind
{
    /// <summary>
    /// The action declares no outputs, so it runs on every build.
    /// </summary>
    NoOutputs,

    /// <summary>
    /// The build was asked to run every action (for example after a clean).
    /// </summary>
    Forced,

    /// <summary>
    /// No compiler dependency file exists from a previous successful compile.
    /// </summary>
    NoDependencyInformation,

    /// <summary>
    /// The command line written to the action's response file changed.
    /// </summary>
    CommandChanged,

    /// <summary>
    /// The content fingerprint of the action's inputs, headers or command differs from the last successful run.
    /// </summary>
    ContentChanged,

    /// <summary>
    /// A dependency produced new outputs during this build.
    /// </summary>
    DependencyRebuilt,

    /// <summary>
    /// An output file does not exist.
    /// </summary>
    MissingOutput,

    /// <summary>
    /// An input file does not exist.
    /// </summary>
    MissingInput,

    /// <summary>
    /// An output of a dependency does not exist.
    /// </summary>
    MissingDependencyOutput,

    /// <summary>
    /// An input, or an output of a dependency, is newer than the action's oldest output.
    /// </summary>
    NewerInput
}

/// <summary>
/// The reason an action is out of date, as found by <see cref="ActionGraph.GetOutOfDateReason"/>.
/// </summary>
/// <param name="Kind">What made the action out of date.</param>
/// <param name="Path">The file involved, when there is one.</param>
/// <param name="Dependency">The dependency involved, for <see cref="OutOfDateReasonKind.DependencyRebuilt"/>.</param>
public sealed record OutOfDateReason(OutOfDateReasonKind Kind, string? Path = null, BuildAction? Dependency = null)
{
    /// <summary>
    /// A one-line description, with paths made relative to <paramref name="baseDirectory"/> when given.
    /// </summary>
    public string Describe(string? baseDirectory = null)
    {
        var path = Path == null ? null : MakeRelative(Path, baseDirectory);
        return Kind switch
        {
            OutOfDateReasonKind.NoOutputs => "declares no outputs, so it always runs",
            OutOfDateReasonKind.Forced => "forced",
            OutOfDateReasonKind.NoDependencyInformation => "no dependency file from a previous successful compile",
            OutOfDateReasonKind.CommandChanged => $"command line changed ({path})",
            OutOfDateReasonKind.ContentChanged => "inputs, headers or command changed since the last successful run",
            OutOfDateReasonKind.DependencyRebuilt => $"dependency re-ran: {Dependency?.Description}",
            OutOfDateReasonKind.MissingOutput => $"output missing: {path}",
            OutOfDateReasonKind.MissingInput => $"input missing: {path}",
            OutOfDateReasonKind.MissingDependencyOutput => $"dependency output missing: {path}",
            OutOfDateReasonKind.NewerInput => $"input newer than output: {path}",
            _ => Kind.ToString()
        };
    }

    internal static string MakeRelative(string path, string? baseDirectory)
    {
        if (string.IsNullOrEmpty(baseDirectory))
        {
            return path;
        }

        var relative = System.IO.Path.GetRelativePath(baseDirectory, path);
        return relative.StartsWith("..", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(relative) ? path : relative;
    }
}

/// <summary>
/// An action and why it would run, as predicted by <see cref="ActionGraphPlan"/>.
/// </summary>
/// <param name="Action">The action.</param>
/// <param name="Reason">Why it would run; null when it is up to date.</param>
/// <param name="Detail">More specific cause found by inspecting the action's files, when one was found.</param>
public sealed record PlannedAction(BuildAction Action, OutOfDateReason? Reason, string? Detail = null)
{
    /// <summary>
    /// Whether the action would run.
    /// </summary>
    public bool WillRun => Reason != null;
}

/// <summary>
/// Predicts which actions of a graph a build would run, and why, without executing anything.
/// </summary>
public static class ActionGraphPlan
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// Evaluates every pending action in dependency order. An action whose dependency would produce outputs
    /// is reported as <see cref="OutOfDateReasonKind.DependencyRebuilt"/>, as it would be during a build.
    /// Action statuses are not changed.
    /// </summary>
    /// <param name="graph">The graph to evaluate.</param>
    /// <param name="force">Report every action as <see cref="OutOfDateReasonKind.Forced"/>.</param>
    public static IReadOnlyList<PlannedAction> Create(ActionGraph graph, bool force = false)
    {
        var willRun = new HashSet<BuildAction>();
        var plan = new List<PlannedAction>();
        foreach (var action in graph.GetTopologicalOrder())
        {
            OutOfDateReason? reason;
            if (force)
            {
                reason = new OutOfDateReason(OutOfDateReasonKind.Forced);
            }
            else
            {
                var rebuiltDependency = action.Dependencies.FirstOrDefault(dependency =>
                    dependency.Outputs.Count > 0 && willRun.Contains(dependency));
                reason = rebuiltDependency != null
                    ? new OutOfDateReason(OutOfDateReasonKind.DependencyRebuilt, Dependency: rebuiltDependency)
                    : graph.GetOutOfDateReason(action);
            }

            if (reason != null)
            {
                willRun.Add(action);
            }

            plan.Add(new PlannedAction(action, reason, reason == null ? null : FindDetail(action, reason)));
        }

        return plan;
    }

    /// <summary>
    /// For a content or command change, looks for the newest input (including headers listed in the compiler's
    /// dependency file) that is newer than the action's oldest output.
    /// </summary>
    internal static string? FindDetail(BuildAction action, OutOfDateReason reason)
    {
        if (reason.Kind is not (OutOfDateReasonKind.ContentChanged or OutOfDateReasonKind.CommandChanged) ||
            action.Outputs.Count == 0 || action.Outputs.Any(output => !File.Exists(output.Path)))
        {
            return null;
        }

        var oldestOutput = action.Outputs.Min(output => File.GetLastWriteTimeUtc(output.Path));
        var newerInput = action.Inputs
            .Where(input => !input.IgnoreTimestamp && File.Exists(input.Path))
            .Select(input => (input.Path, Time: File.GetLastWriteTimeUtc(input.Path)))
            .Where(input => input.Time >= oldestOutput)
            .OrderByDescending(input => input.Time)
            .FirstOrDefault();
        if (newerInput.Path != null)
        {
            return $"changed: {newerInput.Path}";
        }

        foreach (var output in action.Outputs)
        {
            var header = ReadDependencies(output.Path, action.WorkingDirectory)
                .Where(File.Exists)
                .Select(path => (Path: path, Time: File.GetLastWriteTimeUtc(path)))
                .Where(dependency => dependency.Time >= oldestOutput)
                .OrderByDescending(dependency => dependency.Time)
                .FirstOrDefault();
            if (header.Path != null)
            {
                return $"header changed: {WithFileSystemCasing(header.Path)}";
            }
        }

        return reason.Kind == OutOfDateReasonKind.ContentChanged
            ? "no input is newer than the output: the command line, compiler, environment or file content changed"
            : null;
    }

    /// <summary>
    /// MSVC writes dependency paths in lower case; this spells <paramref name="path"/> as the file system does.
    /// </summary>
    internal static string WithFileSystemCasing(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return path;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            var root = Path.GetPathRoot(fullPath)!;
            var result = root.ToUpperInvariant();
            foreach (var segment in fullPath[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Directory.EnumerateFileSystemEntries(result, segment).FirstOrDefault() is not { } entry)
                {
                    return path;
                }

                result = entry;
            }

            return result;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return path;
        }
    }

    private static IEnumerable<string> ReadDependencies(string outputPath, string workingDirectory)
    {
        // The dependency file sits next to the output: <output>.deps.json (MSVC) or <output>.d (clang/GCC).
        if (CompilerDependencyFile.TryRead($"{outputPath}.deps.json", CompilerDependencyFormat.MsvcJson, workingDirectory, out var msvc))
        {
            return msvc;
        }

        return CompilerDependencyFile.TryRead($"{outputPath}.d", CompilerDependencyFormat.Make, workingDirectory, out var make)
            ? make
            : [];
    }

    /// <summary>
    /// Whether <paramref name="action"/> reads or produces <paramref name="file"/>: as a declared input or output,
    /// through the dependency file of a previous compile, or as a source that a generated (for example unity)
    /// source file includes.
    /// </summary>
    public static bool Involves(BuildAction action, string file)
    {
        var fullPath = Path.GetFullPath(file);
        if (action.Inputs.Any(input => PathComparer.Equals(Path.GetFullPath(input.Path), fullPath)) ||
            action.Outputs.Any(output => PathComparer.Equals(Path.GetFullPath(output.Path), fullPath)) ||
            action.Outputs.Any(output => ReadDependencies(output.Path, action.WorkingDirectory)
                .Any(dependency => PathComparer.Equals(dependency, fullPath))))
        {
            return true;
        }

        var fileName = Path.GetFileName(fullPath);
        return action.Inputs
            .Where(input => IsGeneratedSource(input.Path) && File.Exists(input.Path))
            .Any(input => File.ReadAllText(input.Path).Contains(fileName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsGeneratedSource(string path)
    {
        var segments = Path.GetFullPath(path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetExtension(path) is ".cpp" or ".cc" or ".cxx" or ".c" or ".m" or ".mm" &&
            segments.Contains("Intermediate", StringComparer.OrdinalIgnoreCase);
    }
}
