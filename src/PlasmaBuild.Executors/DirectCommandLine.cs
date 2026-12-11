// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;

namespace PlasmaBuild.Executors;

/// <summary>
/// Recognises command lines that are just an executable and its arguments, so they can be started without a
/// command shell. Words may be bare or double-quoted; quoted text is taken literally, so paths containing
/// <c>$</c>, backticks or <c>%</c> are passed as written instead of being expanded by a shell.
/// </summary>
public static class DirectCommandLine
{
    /// <summary>
    /// Splits <paramref name="commandLine"/> into an executable and arguments. Returns false when the command
    /// needs a shell: operators, redirection, variables or globbing outside quotes, an unterminated quote, or
    /// an executable that is not an existing file given by an absolute path (and, on Windows, a .exe or .com).
    /// </summary>
    public static bool TrySplit(string commandLine, out string executable, out IReadOnlyList<string> arguments)
    {
        executable = string.Empty;
        arguments = [];
        if (!TryTokenize(commandLine, out var tokens) || tokens.Count == 0)
            return false;

        var candidate = tokens[0];
        if (!Path.IsPathFullyQualified(candidate) || !File.Exists(candidate))
            return false;
        if (OperatingSystem.IsWindows() &&
            Path.GetExtension(candidate).ToLowerInvariant() is not (".exe" or ".com"))
            return false;

        executable = candidate;
        arguments = tokens.Skip(1).ToList();
        return true;
    }

    private static bool TryTokenize(string commandLine, out List<string> tokens)
    {
        tokens = [];
        var token = new StringBuilder();
        var inToken = false;
        var index = 0;
        while (index < commandLine.Length)
        {
            var character = commandLine[index];
            if (character is ' ' or '\t')
            {
                if (inToken)
                {
                    tokens.Add(token.ToString());
                    token.Clear();
                    inToken = false;
                }

                index++;
                continue;
            }

            inToken = true;
            if (character == '"')
            {
                var closing = commandLine.IndexOf('"', index + 1);
                if (closing < 0)
                    return false;

                var quoted = commandLine.AsSpan(index + 1, closing - index - 1);
                // On Windows a tool reads \" as an escaped quote, so the shell form would not mean the literal text.
                if (OperatingSystem.IsWindows() && quoted.EndsWith("\\"))
                    return false;

                token.Append(quoted);
                index = closing + 1;
                continue;
            }

            if (!IsPlainCharacter(character))
                return false;

            token.Append(character);
            index++;
        }

        if (inToken)
            tokens.Add(token.ToString());
        return true;
    }

    private static bool IsPlainCharacter(char character) =>
        char.IsLetterOrDigit(character) ||
        character is '-' or '_' or '.' or '/' or ':' or '@' or '=' or '+' or ',' ||
        (character == '\\' && OperatingSystem.IsWindows());
}
