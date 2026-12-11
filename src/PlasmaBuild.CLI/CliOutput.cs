// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.CommandLine.Invocation;
using Spectre.Console;

namespace PlasmaBuild.CLI;

/// <summary>
/// How much the CLI prints.
/// </summary>
public enum OutputVerbosity
{
    /// <summary>
    /// Errors and the final summary only.
    /// </summary>
    Quiet,

    /// <summary>
    /// The default output.
    /// </summary>
    Normal,

    /// <summary>
    /// Also prints the command line of every action that runs.
    /// </summary>
    Verbose
}

/// <summary>
/// Global output options (<c>--verbose</c>, <c>--quiet</c>, <c>--no-color</c>) and the <c>--sdk-root</c> option,
/// applied around every command invocation.
/// </summary>
public static class CliOutput
{
    /// <summary>
    /// Environment variable that build rules read to find the engine SDK; <c>--sdk-root</c> sets it.
    /// </summary>
    public const string SdkRootEnvironmentVariable = "PLASMA_SDK_ROOT";

    /// <summary>
    /// Line width used when output is redirected, wide enough that paths and diagnostics are not wrapped.
    /// </summary>
    internal const int RedirectedWidth = 2048;

    private static readonly AsyncLocal<OutputVerbosity?> CurrentVerbosity = new();

    /// <summary>
    /// Verbosity of the current invocation.
    /// </summary>
    public static OutputVerbosity Verbosity => CurrentVerbosity.Value ?? OutputVerbosity.Normal;

    /// <summary>
    /// Creates the <c>--sdk-root</c> global option.
    /// </summary>
    public static Option<string?> CreateSdkRootOption() => new(
        "--sdk-root",
        $"Engine SDK root that build rules use (sets {SdkRootEnvironmentVariable} for this run and the tools it starts)");

    /// <summary>
    /// Middleware that applies the global options before the command runs and restores the previous state after it.
    /// </summary>
    public static InvocationMiddleware CreateMiddleware(
        Option<bool> verboseOption,
        Option<bool> quietOption,
        Option<bool> noColorOption,
        Option<string?> sdkRootOption)
    {
        return async (context, next) =>
        {
            var parse = context.ParseResult;
            var verbose = parse.GetValueForOption(verboseOption);
            var quiet = parse.GetValueForOption(quietOption);
            if (verbose && quiet)
            {
                AnsiConsole.MarkupLine("[red]Error:[/] --verbose and --quiet cannot be combined.");
                context.ExitCode = 1;
                return;
            }

            var sdkRoot = parse.GetValueForOption(sdkRootOption);
            if (sdkRoot != null && !Directory.Exists(sdkRoot))
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] SDK root '{sdkRoot.EscapeMarkup()}' does not exist.");
                context.ExitCode = 1;
                return;
            }

            var previousSdkRoot = Environment.GetEnvironmentVariable(SdkRootEnvironmentVariable);
            var previousConsole = AnsiConsole.Console;
            CurrentVerbosity.Value = quiet ? OutputVerbosity.Quiet : verbose ? OutputVerbosity.Verbose : OutputVerbosity.Normal;
            try
            {
                if (sdkRoot != null)
                {
                    Environment.SetEnvironmentVariable(SdkRootEnvironmentVariable, Path.GetFullPath(sdkRoot));
                }

                AnsiConsole.Console = CreateConsole(
                    noColor: parse.GetValueForOption(noColorOption) ||
                        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")),
                    redirected: Console.IsOutputRedirected);
                await next(context);
            }
            finally
            {
                AnsiConsole.Console = previousConsole;
                CurrentVerbosity.Value = null;
                if (sdkRoot != null)
                {
                    Environment.SetEnvironmentVariable(SdkRootEnvironmentVariable, previousSdkRoot);
                }
            }
        };
    }

    /// <summary>
    /// Creates the console for an invocation. Without colour, no ANSI sequences are written. When output is
    /// redirected (for example to an IDE or editor), lines are not wrapped at 80 columns, so paths and compiler
    /// diagnostics stay on one line.
    /// </summary>
    internal static IAnsiConsole CreateConsole(bool noColor, bool redirected, TextWriter? output = null)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = noColor ? AnsiSupport.No : AnsiSupport.Detect,
            ColorSystem = noColor ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect,
            Out = new AnsiConsoleOutput(output ?? Console.Out)
        });
        if (redirected)
        {
            console.Profile.Width = RedirectedWidth;
        }

        return console;
    }
}
