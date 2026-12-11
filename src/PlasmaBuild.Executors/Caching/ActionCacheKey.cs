// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Executors.Caching;

/// <summary>
/// Cache keys for actions. A key covers the action type, working directory, command line, the tool binary's
/// content, the environment, every declared input's content and the output paths, with the project root written
/// as a token so other checkouts produce the same key. Headers a compiler reads are not declared inputs; for
/// actions with a dependency file the key selects a manifest of header sets (see <see cref="DependencyKey"/>).
/// </summary>
internal static class ActionCacheKey
{
    private const string Version = "plasmabuild-action-v1";
    private const string DependencyVersion = "plasmabuild-dependencies-v1";

    /// <summary>
    /// Whether results of <paramref name="action"/> may be cached: a compile, precompiled header, link or archive
    /// that runs a tool and declares outputs. Output-less actions are always-run hooks and are never cached.
    /// Custom build steps are never cached because their inputs are often not fully declared.
    /// </summary>
    public static bool IsCacheable(BuildAction action) =>
        action.ManagedAction == null &&
        !action.ContinueOnError &&
        action.Outputs.Count > 0 &&
        action.Type is ActionType.Compile or ActionType.GeneratePCH or ActionType.Link or ActionType.Archive;

    /// <summary>
    /// The action's key, or null when it cannot be complete because the tool or a declared input is missing.
    /// Call it only once every dependency has finished, so generated inputs are hashed as they will be read.
    /// </summary>
    public static ContentDigest? Compute(
        BuildAction action,
        CachePaths paths,
        FileDigestCache files,
        IDigestCalculator calculator)
    {
        var tool = TryGetTool(action);
        var toolDigest = tool == null ? null : files.TryGetDigest(tool);
        if (toolDigest == null)
            return null;

        var content = new StringBuilder();
        content.Append(Version).Append('\n');
        content.Append("type|").Append(action.Type).Append('\n');
        content.Append("cwd|").Append(paths.ToKey(action.WorkingDirectory)).Append('\n');
        content.Append("command|").Append(paths.ReplaceRoot(action.CommandLine)).Append('\n');
        content.Append("tool|").Append(paths.ToKey(tool!)).Append('|').Append(toolDigest.Value).Append('\n');
        foreach (var (name, value) in action.Environment.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            content.Append("env|").Append(name).Append('=').Append(paths.ReplaceRoot(value)).Append('\n');

        var inputs = new List<string>();
        foreach (var input in action.Inputs)
        {
            // Synthetic state files hold absolute paths and header digests from the previous build; what they
            // track is covered by the command, the declared inputs and the dependency manifest.
            if (input.IgnoreTimestamp)
                continue;

            var digest = IsResponseFile(action, input.Path)
                ? files.TryGetTextDigest(input.Path, paths.ReplaceRoot)
                : files.TryGetDigest(input.Path);
            if (digest == null)
                return null;

            inputs.Add($"input|{paths.ToKey(input.Path)}|{digest.Value}");
        }

        inputs.Sort(StringComparer.Ordinal);
        foreach (var input in inputs)
            content.Append(input).Append('\n');
        foreach (var output in action.Outputs)
            content.Append("output|").Append(paths.ToKey(output.Path)).Append('\n');
        foreach (var output in action.SideOutputs)
            content.Append("side|").Append(paths.ToKey(output)).Append('\n');
        if (action.DependencyFile != null)
        {
            content.Append("depfile|").Append(paths.ToKey(action.DependencyFile)).Append('|')
                .Append(action.DependencyFormat).Append('\n');
        }

        return calculator.ComputeDigest(content.ToString());
    }

    /// <summary>
    /// Key of a result for <paramref name="actionKey"/> given the content of every file the compiler read.
    /// </summary>
    public static ContentDigest DependencyKey(
        ContentDigest actionKey,
        IEnumerable<DependencyManifest.Dependency> dependencies,
        IDigestCalculator calculator)
    {
        var content = new StringBuilder();
        content.Append(DependencyVersion).Append('\n').Append(actionKey).Append('\n');
        foreach (var dependency in dependencies.OrderBy(dependency => dependency.Path, StringComparer.Ordinal))
            content.Append(dependency.Path).Append('|').Append(dependency.Hash).Append('/').Append(dependency.Size).Append('\n');

        return calculator.ComputeDigest(content.ToString());
    }

    /// <summary>
    /// The executable a command line starts: its first, possibly quoted, token. Null when it is not a file.
    /// </summary>
    internal static string? TryGetTool(BuildAction action)
    {
        var commandLine = action.CommandLine.TrimStart();
        string tool;
        if (commandLine.StartsWith('"'))
        {
            var end = commandLine.IndexOf('"', 1);
            if (end < 0)
                return null;
            tool = commandLine[1..end];
        }
        else
        {
            var end = commandLine.IndexOfAny([' ', '\t']);
            tool = end < 0 ? commandLine : commandLine[..end];
        }

        if (tool.Length == 0)
            return null;

        try
        {
            var path = Path.GetFullPath(tool, action.WorkingDirectory);
            return File.Exists(path) ? path : null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool IsResponseFile(BuildAction action, string path) =>
        action.CommandLine.Contains($"@\"{path}\"", StringComparison.Ordinal) ||
        action.CommandLine.Contains($"@{path}", StringComparison.Ordinal);
}
