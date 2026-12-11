// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using PlasmaBuild.CLI.Reporting;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Provides the <c>explain</c> command, which reports why each action of a target is out of date without
/// running anything.
/// </summary>
public static class ExplainCommand
{
    public static Command Create()
    {
        var command = new Command("explain", "Explain why the actions of a target would run, without building");

        var targetArgument = new Argument<string?>(
            "target",
            () => null,
            "The target to explain (uses .target.cs if not specified)");
        var fileOption = new Option<string?>(
            "--file",
            "Only actions that read or produce this source file (including through headers and unity files), up to date or not");
        var allOption = new Option<bool>("--all", "Also list actions that are up to date");
        var platformOption = new Option<string?>(["--platform", "-p"], "Target platform");
        var configOption = new Option<string>(["--configuration", "-c"], () => "Development", "Build configuration");
        var archOption = new Option<string?>(["--arch", "-a"], "Target architecture");
        var monolithicOption = new Option<bool>("--monolithic", "Explain the monolithic build");
        var noUnityOption = new Option<bool>("--no-unity", "Explain a build that compiles each source separately");
        var resultJsonOption = new Option<string?>("--result-json", "Also write the planned actions and reasons as JSON to this file");

        command.AddArgument(targetArgument);
        command.AddOption(fileOption);
        command.AddOption(allOption);
        command.AddOption(platformOption);
        command.AddOption(configOption);
        command.AddOption(archOption);
        command.AddOption(monolithicOption);
        command.AddOption(noUnityOption);
        command.AddOption(resultJsonOption);

        command.SetHandler(async context =>
        {
            var parse = context.ParseResult;
            var file = parse.GetValueForOption(fileOption);
            var session = new BuildSessionOptions
            {
                Command = "explain",
                Explain = true,
                ExplainFile = file == null ? null : Path.GetFullPath(file),
                IncludeUpToDate = parse.GetValueForOption(allOption),
                ResultJsonPath = parse.GetValueForOption(resultJsonOption)
            };

            context.ExitCode = await BuildSession.RunAsync(session, () => BuildCommand.ExecuteBuildAsync(
                parse.GetValueForArgument(targetArgument),
                parse.GetValueForOption(platformOption),
                parse.GetValueForOption(configOption) ?? "Development",
                parse.GetValueForOption(archOption),
                jobs: null,
                clean: false,
                distribute: false,
                coordinator: null,
                diagnosticsFormat: "console",
                monolithic: parse.GetValueForOption(monolithicOption),
                noUnity: parse.GetValueForOption(noUnityOption)));
        });

        return command;
    }
}
