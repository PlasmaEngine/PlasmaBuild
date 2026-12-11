// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Toolchains;

/// <summary>
/// How a tool tokenizes response files.
/// </summary>
public enum ResponseFileQuoting
{
    /// <summary>
    /// Windows rules: backslashes are literal except before a double quote (MSVC, most Windows-hosted Clang drivers).
    /// </summary>
    Windows,

    /// <summary>
    /// GNU rules: a backslash escapes the next character, so literal backslashes must be doubled.
    /// </summary>
    Gnu
}

/// <summary>
/// Writes arguments in a tool's response-file quoting style.
/// </summary>
public static class ResponseFileFormatter
{
    /// <summary>
    /// How tools built for the host operating system tokenize response files by default: Windows rules on Windows,
    /// GNU rules everywhere else. Clang, for example, picks its response-file rules from the OS it runs on, not
    /// from the target.
    /// </summary>
    public static ResponseFileQuoting HostQuoting => OperatingSystem.IsWindows() ? ResponseFileQuoting.Windows : ResponseFileQuoting.Gnu;

    /// <summary>
    /// Formats one argument (which may already contain quoted values) for a response file. Arguments are
    /// written with Windows rules, so <c>\"</c> is a literal quote (for example in <c>-DNAME=\"Value\"</c>).
    /// </summary>
    public static string Format(string argument, ResponseFileQuoting quoting) =>
        quoting == ResponseFileQuoting.Gnu ? ToGnu(argument) : argument;

    /// <summary>
    /// Formats all arguments for a response file.
    /// </summary>
    public static IReadOnlyList<string> Format(IReadOnlyList<string> arguments, ResponseFileQuoting quoting) =>
        quoting == ResponseFileQuoting.Windows ? arguments : arguments.Select(argument => Format(argument, quoting)).ToList();

    /// <summary>
    /// Rewrites Windows-rule escapes with GNU rules. Under Windows rules, backslashes are literal unless they
    /// precede a quote: 2n backslashes and a quote are n backslashes and a delimiter, 2n+1 backslashes and a
    /// quote are n backslashes and a literal quote. GNU rules escape every literal backslash and quote.
    /// </summary>
    private static string ToGnu(string argument)
    {
        var builder = new System.Text.StringBuilder(argument.Length + 8);
        var index = 0;
        while (index < argument.Length)
        {
            if (argument[index] != '\\')
            {
                builder.Append(argument[index++]);
                continue;
            }

            var runStart = index;
            while (index < argument.Length && argument[index] == '\\')
            {
                index++;
            }

            var backslashes = index - runStart;
            if (index < argument.Length && argument[index] == '"')
            {
                builder.Append('\\', backslashes / 2 * 2);
                builder.Append(backslashes % 2 == 1 ? "\\\"" : "\"");
                index++;
            }
            else
            {
                builder.Append('\\', backslashes * 2);
            }
        }

        return builder.ToString();
    }
}
