// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.RegularExpressions;

namespace PlasmaBuild.CLI.Reporting;

/// <summary>
/// Severity of a compiler, linker or build diagnostic.
/// </summary>
public enum DiagnosticSeverity
{
    Warning,
    Error
}

/// <summary>
/// A diagnostic parsed from tool output (MSVC, clang or GCC formats) or reported by PlasmaBuild itself.
/// </summary>
/// <param name="Severity">Error or warning; fatal errors are errors.</param>
/// <param name="File">Source file, or null for a diagnostic without a location.</param>
/// <param name="Line">1-based line, or null.</param>
/// <param name="Column">1-based column, or null.</param>
/// <param name="Code">Diagnostic code such as C4189, LNK2019, -Wunused-variable or PB1005, or null.</param>
/// <param name="Message">Diagnostic text.</param>
public sealed record CompilerDiagnostic(
    DiagnosticSeverity Severity,
    string? File,
    int? Line,
    int? Column,
    string? Code,
    string Message)
{
    /// <summary>
    /// The tool or origin named in a diagnostic without a file location, for example <c>LINK</c> or <c>clang</c>.
    /// </summary>
    public string? Origin { get; init; }

    /// <summary>
    /// The line as the tool printed it.
    /// </summary>
    public string? RawLine { get; init; }

    /// <summary>
    /// Key that identifies the same diagnostic reported by several translation units.
    /// </summary>
    public string DeduplicationKey =>
        $"{Severity}|{NormalizePath(File)}|{Line}|{Column}|{Code}|{Message}".ToUpperInvariant();

    /// <summary>
    /// The diagnostic in MSVC form, which Visual Studio, VS Code problem matchers and most editors recognise:
    /// <c>file(line,column): warning CODE: message</c>.
    /// </summary>
    public override string ToString()
    {
        var severity = Severity == DiagnosticSeverity.Error ? "error" : "warning";
        var code = Code == null ? "" : $" {Code}";
        var location = File == null
            ? Origin ?? "PlasmaBuild"
            : Line == null ? File
            : Column == null ? $"{File}({Line})"
            : $"{File}({Line},{Column})";
        return $"{location}: {severity}{code}: {Message}";
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return path;
        }

        try
        {
            return Path.GetFullPath(path).Replace('\\', '/');
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.Replace('\\', '/');
        }
    }
}

/// <summary>
/// Parses errors and warnings from compiler and linker output.
/// </summary>
public static partial class CompilerDiagnosticParser
{
    // MSVC: C:\src\a.cpp(12): warning C4189: 'x': local variable is initialized but not referenced
    //       C:\src\a.cpp(12,5): error C2065: 'y': undeclared identifier
    [GeneratedRegex(
        @"^\s*(?<file>[^\s(][^(]*?)\((?<line>\d+)(?:,(?<column>\d+))?(?:[-,]\d+)*\)\s*:\s*(?:\w+\s+)?(?<severity>fatal error|error|warning)\s*(?<code>[A-Za-z]+\d+)?\s*:\s*(?<message>.*)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex MsvcLocated();

    // MSVC without a location: LINK : fatal error LNK1561: entry point must be defined
    //                          cl : command line warning D9025: overriding '/W3' with '/W4'
    //                          Main.obj : error LNK2019: unresolved external symbol ...
    [GeneratedRegex(
        @"^\s*(?<origin>\S.*?)\s+:\s+(?:command line\s+)?(?<severity>fatal error|error|warning)\s+(?<code>[A-Za-z]+\d+)\s*:\s*(?<message>.*)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex MsvcUnlocated();

    // clang/GCC: /src/a.cpp:12:5: warning: unused variable 'x' [-Wunused-variable]
    [GeneratedRegex(
        @"^\s*(?<file>.+?):(?<line>\d+):(?:(?<column>\d+):)?\s+(?<severity>fatal error|error|warning):\s+(?<message>.*?)(?:\s+\[(?<code>-W[^\]]+|[^\]\s]+)\])?\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClangLocated();

    // clang/linker without a location: clang: error: linker command failed with exit code 1
    //                                  ld.lld: error: undefined symbol: Foo
    [GeneratedRegex(
        @"^\s*(?<origin>[^\s:]+):\s+(?<severity>fatal error|error|warning):\s+(?<message>.*)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClangUnlocated();

    /// <summary>
    /// Parses every recognised diagnostic line of <paramref name="output"/>, in order. Notes and unrecognised
    /// lines are skipped.
    /// </summary>
    public static IReadOnlyList<CompilerDiagnostic> Parse(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        var diagnostics = new List<CompilerDiagnostic>();
        using var reader = new StringReader(output);
        while (reader.ReadLine() is { } line)
        {
            if (TryParseLine(line, out var diagnostic))
            {
                diagnostics.Add(diagnostic);
            }
        }

        return diagnostics;
    }

    /// <summary>
    /// Parses one line of tool output.
    /// </summary>
    public static bool TryParseLine(string line, out CompilerDiagnostic diagnostic)
    {
        diagnostic = null!;
        if (line.Length > 8192 || !line.Contains("error", StringComparison.Ordinal) && !line.Contains("warning", StringComparison.Ordinal))
        {
            return false;
        }

        var match = MsvcLocated().Match(line);
        if (match.Success)
        {
            diagnostic = Create(match, line, origin: null);
            return true;
        }

        match = ClangLocated().Match(line);
        if (match.Success)
        {
            diagnostic = Create(match, line, origin: null);
            return true;
        }

        match = MsvcUnlocated().Match(line);
        if (!match.Success)
        {
            match = ClangUnlocated().Match(line);
        }

        if (match.Success)
        {
            diagnostic = Create(match, line, match.Groups["origin"].Value.Trim());
            return true;
        }

        return false;
    }

    private static CompilerDiagnostic Create(Match match, string line, string? origin)
    {
        static int? Number(Group group) => group.Success && int.TryParse(group.Value, out var value) ? value : null;
        var file = match.Groups["file"];
        var code = match.Groups["code"];
        return new CompilerDiagnostic(
            match.Groups["severity"].Value == "warning" ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error,
            file.Success ? file.Value.Trim() : null,
            Number(match.Groups["line"]),
            Number(match.Groups["column"]),
            code.Success && code.Value.Length > 0 ? code.Value : null,
            match.Groups["message"].Value.Trim())
        {
            Origin = origin,
            RawLine = line
        };
    }
}
