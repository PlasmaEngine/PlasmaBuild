// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;
using System.Text.RegularExpressions;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// One gitignore-style pattern from a <c>.plasmabuildignore</c> file (or a built-in default), relative to the
/// directory that holds the file.
/// </summary>
/// <remarks>
/// Supported syntax: <c>#</c> comments, <c>!</c> negation, a trailing <c>/</c> for directories only, a leading or
/// inner <c>/</c> to anchor the pattern to the file's directory, and the wildcards <c>*</c>, <c>?</c>,
/// <c>[...]</c> and <c>**</c>. A pattern without a slash matches a name at any depth. Backslashes are read as
/// path separators, so Windows-style paths work; <c>\!</c> and <c>\#</c> at the start escape a literal character.
/// </remarks>
internal sealed class RuleIgnorePattern
{
    private static readonly bool IgnoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    private readonly Regex _regex;

    private RuleIgnorePattern(string baseDirectory, Regex regex, bool negated, bool directoryOnly, string text)
    {
        BaseDirectory = baseDirectory;
        _regex = regex;
        Negated = negated;
        DirectoryOnly = directoryOnly;
        Text = text;
    }

    /// <summary>
    /// Full path of the directory the pattern is relative to.
    /// </summary>
    public string BaseDirectory { get; }

    /// <summary>
    /// Whether the pattern re-includes paths an earlier pattern ignored (<c>!pattern</c>).
    /// </summary>
    public bool Negated { get; }

    /// <summary>
    /// Whether the pattern only matches directories (<c>pattern/</c>).
    /// </summary>
    public bool DirectoryOnly { get; }

    /// <summary>
    /// The pattern as written.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Parses one line of an ignore file. Returns null for blank lines and comments.
    /// </summary>
    public static RuleIgnorePattern? Parse(string line, string baseDirectory)
    {
        var text = line.TrimEnd();
        if (text.Length == 0 || text.StartsWith('#'))
        {
            return null;
        }

        var pattern = text;
        var negated = false;
        if (pattern.StartsWith('!'))
        {
            negated = true;
            pattern = pattern[1..];
        }
        else if (pattern.StartsWith("\\!", StringComparison.Ordinal) || pattern.StartsWith("\\#", StringComparison.Ordinal))
        {
            pattern = pattern[1..];
        }

        pattern = pattern.Replace('\\', '/');
        var directoryOnly = pattern.EndsWith('/');
        pattern = pattern.TrimEnd('/');
        if (pattern.Length == 0)
        {
            return null;
        }

        // A slash anywhere but at the end anchors the pattern to the ignore file's directory.
        var anchored = pattern.Contains('/');
        pattern = pattern.TrimStart('/');
        if (pattern.Length == 0)
        {
            return null;
        }

        var expression = (anchored ? "^" : "^(?:.*/)?") + GlobToRegex(pattern) + "$";
        var options = RegexOptions.CultureInvariant | (IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        return new RuleIgnorePattern(baseDirectory, new Regex(expression, options), negated, directoryOnly, text);
    }

    /// <summary>
    /// Whether the pattern matches a path.
    /// </summary>
    /// <param name="relativePath">Path relative to <see cref="BaseDirectory"/>, separated by <c>/</c>.</param>
    /// <param name="isDirectory">Whether the path is a directory.</param>
    public bool Matches(string relativePath, bool isDirectory) =>
        (isDirectory || !DirectoryOnly) && _regex.IsMatch(relativePath);

    private static string GlobToRegex(string glob)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*' && i + 1 < glob.Length && glob[i + 1] == '*')
            {
                var atSegmentStart = i == 0 || glob[i - 1] == '/';
                var atSegmentEnd = i + 2 == glob.Length || glob[i + 2] == '/';
                if (atSegmentStart && atSegmentEnd)
                {
                    if (i + 2 == glob.Length)
                    {
                        // "dir/**": everything inside the directory.
                        builder.Append(".*");
                        i += 1;
                    }
                    else
                    {
                        // "**/": zero or more directories.
                        builder.Append("(?:.*/)?");
                        i += 2;
                    }

                    continue;
                }

                builder.Append("[^/]*");
                i += 1;
                continue;
            }

            switch (c)
            {
                case '*':
                    builder.Append("[^/]*");
                    break;
                case '?':
                    builder.Append("[^/]");
                    break;
                case '[':
                    var end = glob.IndexOf(']', i + 1);
                    if (end < 0)
                    {
                        builder.Append("\\[");
                        break;
                    }

                    var set = glob[(i + 1)..end];
                    if (set.StartsWith('!'))
                    {
                        set = "^" + set[1..];
                    }

                    builder.Append('[').Append(set).Append(']');
                    i = end;
                    break;
                default:
                    builder.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }

        return builder.ToString();
    }
}
