// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using Microsoft.CodeAnalysis;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Formats rule compiler diagnostics the way C and C++ compilers report them, so terminals, IDEs and the
/// build result parsers recognise them: <c>path(line,column): error CS0103: message</c>.
/// </summary>
public static class RuleDiagnosticFormatter
{
    /// <summary>
    /// Formats one diagnostic. Lines and columns are 1-based.
    /// </summary>
    public static string Format(Diagnostic diagnostic)
    {
        var severity = diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            _ => "info"
        };
        var message = $"{severity} {diagnostic.Id}: {diagnostic.GetMessage()}";
        var span = diagnostic.Location.GetMappedLineSpan();
        if (!span.IsValid || string.IsNullOrEmpty(span.Path))
        {
            return message;
        }

        var start = span.StartLinePosition;
        return $"{span.Path}({start.Line + 1},{start.Character + 1}): {message}";
    }
}
