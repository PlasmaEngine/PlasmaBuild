// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.CommandLine.Builder;
using System.CommandLine.Parsing;
using System.Reflection;
using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using Spectre.Console;

namespace PlasmaBuild.CLI;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // Installing a plugin replaces its files, so it must not be loaded (and locked) by this process.
        var isPluginInstall = args.Length >= 2 &&
            string.Equals(args[0], "platforms", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(args[1], "install", StringComparison.OrdinalIgnoreCase);
        if (!isPluginInstall)
        {
            LoadPlatformPlugins();
        }

        // Rules read toolchain and SDK paths through BuildContext.Toolchain.
        Core.Configuration.BuildContext.DefaultToolchainResolver = Platforms.PlatformFactory.GetToolchainInfo;

        var rootCommand = new RootCommand("Plasma Build System - C/C++ builds with C# rules and IDE integration")
        {
            Name = "plasmabuild"
        };
        
        // Add commands
        rootCommand.AddCommand(BuildCommand.Create());
        rootCommand.AddCommand(RebuildCommand.Create());
        rootCommand.AddCommand(CleanCommand.Create());
        rootCommand.AddCommand(DeployCommand.Create());
        rootCommand.AddCommand(DeployCommand.CreateRun());
        rootCommand.AddCommand(GenerateCommand.Create());
        rootCommand.AddCommand(AgentCommand.Create());
        rootCommand.AddCommand(CoordinatorCommand.Create());
        rootCommand.AddCommand(InfoCommand.Create());
        rootCommand.AddCommand(InspectCommand.Create());
        rootCommand.AddCommand(ExplainCommand.Create());
        rootCommand.AddCommand(CreateCommand.Create());
        rootCommand.AddCommand(PlatformsCommand.Create());
        rootCommand.AddCommand(UnityCommand.Create());
        rootCommand.AddCommand(CacheCommand.Create());
        
        // Global options
        var verboseOption = new Option<bool>(
            ["--verbose", "-v"],
            "Enable verbose output: print the command line of every action that runs, and stack traces of errors");

        var quietOption = new Option<bool>(
            ["--quiet", "-q"],
            "Print only errors and the final summary");

        var colorOption = new Option<bool>(
            "--no-color",
            "Disable colored output (also when the NO_COLOR environment variable is set)");
        
        var sdkRootOption = CliOutput.CreateSdkRootOption();

        rootCommand.AddGlobalOption(verboseOption);
        rootCommand.AddGlobalOption(quietOption);
        rootCommand.AddGlobalOption(colorOption);
        rootCommand.AddGlobalOption(sdkRootOption);
        PlasmaBuildVersion.Current = PlasmaBuildVersion.FromAssembly(typeof(Program).Assembly);

        var parser = new CommandLineBuilder(rootCommand)
            .UseDefaults()
            .AddMiddleware(CliOutput.CreateMiddleware(verboseOption, quietOption, colorOption, sdkRootOption))
            .UseExceptionHandler((exception, context) =>
            {
                var actionableException = GetActionableException(exception);
                AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(actionableException.Message)}");

                if (context.ParseResult.GetValueForOption(verboseOption))
                {
                    AnsiConsole.WriteException(
                        actionableException,
                        ExceptionFormats.ShortenTypes |
                        ExceptionFormats.ShortenMethods |
                        ExceptionFormats.ShowLinks);
                }

                context.ExitCode = 1;
            })
            .Build();
        
        return await parser.InvokeAsync(args);
    }

    /// <summary>
    /// Loads platform plugins before commands parse platform names. Load failures are reported on
    /// stderr so machine-readable stdout (for example `inspect`) stays valid.
    /// </summary>
    private static void LoadPlatformPlugins()
    {
        var result = PlatformPluginLoader.LoadDefault(Environment.CurrentDirectory);
        foreach (var error in result.Errors)
        {
            var name = error.PluginId ?? error.ManifestPath;
            Console.Error.WriteLine($"warning PB1010: Platform plugin '{name}' was not loaded: {error.Message}");
        }
    }

    internal static Exception GetActionableException(Exception exception)
    {
        while (true)
        {
            if (exception is TargetInvocationException { InnerException: not null } invocationException)
            {
                exception = invocationException.InnerException!;
                continue;
            }

            if (exception is TypeInitializationException { InnerException: not null } initializationException)
            {
                exception = initializationException.InnerException!;
                continue;
            }

            if (exception is AggregateException aggregateException &&
                aggregateException.Flatten().InnerExceptions is [var singleException])
            {
                exception = singleException;
                continue;
            }

            return exception;
        }
    }
}
