// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Graph;
using Spectre.Console;

namespace PlasmaBuild.CLI;

/// <summary>
/// Writes warnings found while building action graphs (unity name clashes, modules compiled with different
/// settings) in the canonical <c>file(line): warning CODE: message</c> form, which Visual Studio and other IDEs
/// link to the file.
/// </summary>
internal static class GraphDiagnosticsWriter
{
    private static readonly object WriteLock = new();

    /// <summary>
    /// Writes each diagnostic on its own line. Safe to call from concurrently building targets.
    /// </summary>
    public static void Write(IEnumerable<GraphDiagnostic> diagnostics, bool plainText)
    {
        lock (WriteLock)
        {
            foreach (var diagnostic in diagnostics)
            {
                if (plainText)
                {
                    Console.WriteLine(diagnostic.ToString());
                }
                else
                {
                    AnsiConsole.MarkupLine($"[yellow]{diagnostic.ToString().EscapeMarkup()}[/]");
                }
            }
        }
    }
}
