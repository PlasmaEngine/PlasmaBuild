// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using PlasmaBuild.CLI.Reporting;
using Spectre.Console;

namespace PlasmaBuild.CLI.Commands;

public static class RebuildCommand
{
    public static Command Create()
    {
        var command = new Command("rebuild", "Clean and rebuild a target and its dependencies");

        var targetArgument = new Argument<string?>(
            "target",
            () => null,
            "The target to rebuild");

        var platformOption = new Option<string?>(
            ["--platform", "-p"],
            "Target platform (default: host platform)");

        var configOption = new Option<string>(
            ["--configuration", "-c"],
            () => "Development",
            "Build configuration (Debug, Development, Release, Shipping)");

        var archOption = new Option<string?>(
            ["--arch", "-a"],
            "Target architecture");

        var jobsOption = new Option<int?>(
            ["--jobs", "-j"],
            "Maximum number of concurrent jobs");

        var emitEventsOption = new Option<bool>(
            "--emit-events",
            "Emit machine-readable JSONL build events for GUI integrations");

        var diagnosticsFormatOption = new Option<string>(
            "--diagnostics-format",
            () => "console",
            "Diagnostics output format (console, visualstudio)");

        var distributeOption = new Option<bool>(
            "--distribute",
            "Use the local coordinator build agent");

        var coordinatorOption = new Option<string?>(
            "--coordinator",
            "Local coordinator address");

        var monolithicOption = new Option<bool>(
            "--monolithic",
            "Rebuild the target as one binary that compiles its library dependencies (output in <platform>_<config>_Monolithic)");
        var noUnityOption = new Option<bool>("--no-unity", "Compile each source separately, overriding unity rules");
        var sequentialTargetsOption = new Option<bool>("--sequential-targets", "Build targets one at a time, retaining parallel compilation");

        command.AddArgument(targetArgument);
        command.AddOption(platformOption);
        command.AddOption(configOption);
        command.AddOption(archOption);
        command.AddOption(jobsOption);
        command.AddOption(emitEventsOption);
        command.AddOption(diagnosticsFormatOption);
        command.AddOption(distributeOption);
        command.AddOption(coordinatorOption);
        command.AddOption(monolithicOption);
        command.AddOption(noUnityOption);
        command.AddOption(sequentialTargetsOption);
        var reportOptions = BuildReportOptions.AddTo(command, includeDryRun: false);
        var codeGenerationArguments = CodeGenerationArguments.AddTo(command);
        var executionOptions = new BuildExecutionOptions.Binder(command);

        command.SetHandler(async (context) =>
        {
            var parse = context.ParseResult;
            var platform = parse.GetValueForOption(platformOption);
            var configuration = parse.GetValueForOption(configOption) ?? "Development";
            var monolithic = parse.GetValueForOption(monolithicOption);
            var emitEvents = parse.GetValueForOption(emitEventsOption);
            var diagnosticsFormat = parse.GetValueForOption(diagnosticsFormatOption) ?? "console";

            // Clean only the folder this rebuild writes: the host platform when none is given, never every platform
            // or architecture.
            if (!PlatformArguments.TryParsePlatform(platform, out var targetPlatform, out var platformError) ||
                !PlatformArguments.TryParseConfiguration(configuration, out var buildConfiguration, out platformError) ||
                !PlatformArguments.TryParseArchitecture(parse.GetValueForOption(archOption), targetPlatform, out var targetArchitecture, out platformError))
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] {platformError.EscapeMarkup()}");
                context.ExitCode = 1;
                return;
            }

            var cleanResult = CleanCommand.CleanFolders(
                Environment.CurrentDirectory,
                targetPlatform.ToString(),
                buildConfiguration.ToString(),
                all: false,
                monolithic: monolithic,
                architecture: targetArchitecture);
            if (cleanResult != 0)
            {
                context.ExitCode = cleanResult;
                return;
            }

            context.ExitCode = await BuildSession.RunAsync(
                reportOptions.CreateSessionOptions(parse, "rebuild", emitEvents, diagnosticsFormat),
                () => BuildCommand.ExecuteBuildAsync(
                    parse.GetValueForArgument(targetArgument),
                    targetPlatform.ToString(),
                    buildConfiguration.ToString(),
                    parse.GetValueForOption(archOption),
                    jobs: parse.GetValueForOption(jobsOption),
                    clean: false,
                    distribute: parse.FindResultFor(distributeOption) == null
                        ? null
                        : parse.GetValueForOption(distributeOption),
                    coordinator: parse.GetValueForOption(coordinatorOption),
                    diagnosticsFormat: diagnosticsFormat,
                    emitEvents: emitEvents,
                    monolithic: monolithic,
                    noUnity: parse.GetValueForOption(noUnityOption),
                    sequentialTargets: parse.GetValueForOption(sequentialTargetsOption),
                    codeGeneration: codeGenerationArguments.Parse(parse),
                    execution: executionOptions.Read(context)));
        });

        return command;
    }
}
