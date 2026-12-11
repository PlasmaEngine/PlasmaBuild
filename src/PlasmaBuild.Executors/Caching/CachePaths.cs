// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;

namespace PlasmaBuild.Executors.Caching;

/// <summary>
/// Writes paths into cache keys relative to the project root, so checkouts in different directories or on
/// different machines share cache entries, and resolves them back against the local root.
/// </summary>
internal sealed class CachePaths
{
    /// <summary>
    /// Stands for the project root in command lines, response files and environment values.
    /// </summary>
    public const string RootToken = "$(PlasmaBuildRoot)";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private readonly string _root;
    private readonly string[] _rootSpellings;

    public CachePaths(string projectRoot)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));
        _rootSpellings = OperatingSystem.IsWindows()
            ? new[] { _root, _root.Replace('\\', '/') }.Distinct(StringComparer.Ordinal).ToArray()
            : [_root];
    }

    /// <summary>
    /// Path relative to the project root with forward slashes, or the full path when it is outside the root.
    /// </summary>
    public string ToKey(string path)
    {
        var fullPath = Path.GetFullPath(path, _root);
        var relative = Path.GetRelativePath(_root, fullPath);
        var outside = Path.IsPathRooted(relative) || relative == ".." ||
                      relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                      relative.StartsWith("../", StringComparison.Ordinal);
        return (outside ? fullPath : relative).Replace('\\', '/');
    }

    /// <summary>
    /// Local full path for a key written by <see cref="ToKey"/>, possibly on another machine.
    /// </summary>
    public string FromKey(string key)
    {
        var path = key.Replace('/', Path.DirectorySeparatorChar);
        return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(_root, path));
    }

    /// <summary>
    /// Replaces every mention of the project root in <paramref name="text"/> with <see cref="RootToken"/>.
    /// </summary>
    public string ReplaceRoot(string text)
    {
        foreach (var root in _rootSpellings)
            text = Replace(text, root);

        return text;
    }

    private static string Replace(string text, string root)
    {
        StringBuilder? builder = null;
        var copied = 0;
        var searchFrom = 0;
        while (searchFrom < text.Length)
        {
            var index = text.IndexOf(root, searchFrom, PathComparison);
            if (index < 0)
                break;

            var end = index + root.Length;
            searchFrom = end;
            // Only whole path components: the root of /work/game must not rewrite /work/game2.
            if (end < text.Length && !IsBoundary(text[end]))
                continue;

            builder ??= new StringBuilder(text.Length);
            builder.Append(text, copied, index - copied).Append(RootToken);
            copied = end;
        }

        if (builder == null)
            return text;

        return builder.Append(text, copied, text.Length - copied).ToString();
    }

    private static bool IsBoundary(char character) =>
        character is '\\' or '/' or '"' or '\'' or ';' or ',' || char.IsWhiteSpace(character);
}
