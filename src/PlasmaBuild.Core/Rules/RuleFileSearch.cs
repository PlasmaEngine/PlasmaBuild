// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.IO.Enumeration;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Finds rule files under a project root.
/// </summary>
/// <remarks>
/// The search walks the tree once and skips build-output folders (see <see cref="DefaultIgnoredDirectories"/>).
/// A <c>.plasmabuildignore</c> file in any folder adds gitignore-style patterns for that folder and everything below
/// it; deeper files and later lines win, and <c>!pattern</c> re-includes a path, including a default folder such as
/// <c>!Binaries/</c> in the root file. Ignored folders are not entered, so nothing below them can be re-included.
/// </remarks>
public static class RuleFileSearch
{
    /// <summary>
    /// Name of the file that controls which folders and files the rule search skips.
    /// </summary>
    public const string IgnoreFileName = ".plasmabuildignore";

    /// <summary>
    /// Folders skipped at any depth unless an ignore file re-includes them: build outputs, IDE state and
    /// package caches, which never hold rules but can hold stale copies of them.
    /// </summary>
    public static IReadOnlyList<string> DefaultIgnoredDirectories { get; } =
    [
        "Intermediate",
        "Binaries",
        ".git",
        ".vs",
        ".vscode",
        ".idea",
        ".plasmabuild",
        "node_modules"
    ];

    /// <summary>
    /// Top-level folders that never contain rules: <c>Output</c> is manual user staging of build results.
    /// </summary>
    private static readonly string[] ExcludedRootFolders = ["Output"];

    private static readonly bool IgnoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    private static readonly EnumerationOptions DirectoryEntryOptions = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0
    };

    /// <summary>
    /// Finds files matching <paramref name="pattern"/> (a file name pattern such as <c>*.target.cs</c>) under
    /// <paramref name="root"/>, skipping ignored folders and files.
    /// </summary>
    public static string[] GetFiles(string root, string pattern) =>
        EnumerateFiles(root)
            .Where(file => FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(file), IgnoreCase))
            .ToArray();

    /// <summary>
    /// Finds every module, target, workspace and helper rule file under <paramref name="root"/> in one walk.
    /// </summary>
    public static RuleFileSet FindRuleFiles(string root)
    {
        var modules = new List<string>();
        var targets = new List<string>();
        var workspaces = new List<string>();
        var helpers = new List<string>();
        var comparison = IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        foreach (var file in EnumerateFiles(root))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".module.cs", comparison))
            {
                modules.Add(file);
            }
            else if (name.EndsWith(".target.cs", comparison))
            {
                targets.Add(file);
            }
            else if (name.EndsWith(".workspace.cs", comparison))
            {
                workspaces.Add(file);
            }
            else if (name.EndsWith(".pb.cs", comparison))
            {
                helpers.Add(file);
            }
        }

        return new RuleFileSet(modules, targets, workspaces, helpers);
    }

    /// <summary>
    /// Enumerates the files under <paramref name="root"/> that the rule search considers, breadth first: the
    /// root's files, then each folder level in turn.
    /// </summary>
    public static IEnumerable<string> EnumerateFiles(string root)
    {
        var fullRoot = Path.GetFullPath(root);
        var queue = new Queue<(string Directory, IReadOnlyList<RuleIgnorePattern> Patterns)>();
        var visitedLinkTargets = new HashSet<string>(IgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        queue.Enqueue((fullRoot, ReadIgnoreFile(fullRoot, GetDefaultPatterns(fullRoot))));

        while (queue.Count > 0)
        {
            var (directory, patterns) = queue.Dequeue();

            foreach (var file in Directory.EnumerateFiles(directory, "*", DirectoryEntryOptions))
            {
                if (!IsIgnored(file, isDirectory: false, patterns))
                {
                    yield return file;
                }
            }

            foreach (var subdirectory in Directory.EnumerateDirectories(directory, "*", DirectoryEntryOptions))
            {
                if (IsIgnored(subdirectory, isDirectory: true, patterns) || !TryVisitLink(subdirectory, visitedLinkTargets))
                {
                    continue;
                }

                queue.Enqueue((subdirectory, ReadIgnoreFile(subdirectory, patterns)));
            }
        }
    }

    /// <summary>
    /// Whether a file is inside an excluded top-level folder of <paramref name="root"/> or a default ignored
    /// folder (see <see cref="DefaultIgnoredDirectories"/>). Ignore files are not read.
    /// </summary>
    public static bool IsExcluded(string root, string file)
    {
        var relative = Path.GetRelativePath(root, file);
        var segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }

        var comparer = IgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return ExcludedRootFolders.Contains(segments[0], StringComparer.OrdinalIgnoreCase) ||
            segments[..^1].Any(segment => DefaultIgnoredDirectories.Contains(segment, comparer));
    }

    private static List<RuleIgnorePattern> GetDefaultPatterns(string root)
    {
        return DefaultIgnoredDirectories.Select(name => $"{name}/")
            .Concat(ExcludedRootFolders.Select(name => $"/{name}/"))
            .Select(pattern => RuleIgnorePattern.Parse(pattern, root)!)
            .ToList();
    }

    private static IReadOnlyList<RuleIgnorePattern> ReadIgnoreFile(string directory, IReadOnlyList<RuleIgnorePattern> inherited)
    {
        var ignoreFile = Path.Combine(directory, IgnoreFileName);
        if (!File.Exists(ignoreFile))
        {
            return inherited;
        }

        var patterns = new List<RuleIgnorePattern>(inherited);
        foreach (var line in File.ReadLines(ignoreFile))
        {
            if (RuleIgnorePattern.Parse(line, directory) is { } pattern)
            {
                patterns.Add(pattern);
            }
        }

        return patterns;
    }

    private static bool IsIgnored(string path, bool isDirectory, IReadOnlyList<RuleIgnorePattern> patterns)
    {
        var ignored = false;
        foreach (var pattern in patterns)
        {
            // Later patterns override earlier ones, so only a pattern of the opposite kind can change the result.
            if (pattern.Negated != ignored)
            {
                continue;
            }

            var relative = Path.GetRelativePath(pattern.BaseDirectory, path).Replace('\\', '/');
            if (pattern.Matches(relative, isDirectory))
            {
                ignored = !pattern.Negated;
            }
        }

        return ignored;
    }

    /// <summary>
    /// Follows a linked folder only the first time its target is reached, so link cycles end.
    /// </summary>
    private static bool TryVisitLink(string directory, HashSet<string> visitedLinkTargets)
    {
        var info = new DirectoryInfo(directory);
        if (!info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return true;
        }

        try
        {
            var target = info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? info.FullName;
            return visitedLinkTargets.Add(Path.TrimEndingDirectorySeparator(target));
        }
        catch (IOException)
        {
            return false;
        }
    }
}

/// <summary>
/// Rule files found under a project root, by kind, in search order.
/// </summary>
public sealed record RuleFileSet(
    IReadOnlyList<string> ModuleFiles,
    IReadOnlyList<string> TargetFiles,
    IReadOnlyList<string> WorkspaceFiles,
    IReadOnlyList<string> HelperFiles)
{
    /// <summary>
    /// Every rule file: modules, then targets, workspaces and helpers.
    /// </summary>
    public IReadOnlyList<string> AllFiles => [.. ModuleFiles, .. TargetFiles, .. WorkspaceFiles, .. HelperFiles];
}
