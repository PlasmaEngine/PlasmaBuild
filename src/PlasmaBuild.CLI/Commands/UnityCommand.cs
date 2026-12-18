// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Optimizations;
using Spectre.Console;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Provides the <c>unity</c> command. <c>unity check</c> plans the unity batches of a target's modules (as a build
/// would, with every source in its batch) and lists the file-local names and macros that clash within a batch, so
/// modules that turned unity builds off can find and fix the clashes.
/// </summary>
public static class UnityCommand
{
    /// <summary>
    /// Creates the <c>unity</c> command and its subcommands.
    /// </summary>
    public static Command Create()
    {
        var command = new Command("unity", "Inspect unity builds");
        command.AddCommand(CreateCheck());
        return command;
    }

    private static Command CreateCheck()
    {
        var command = new Command(
            "check",
            "List file-local names and macros that clash within unity batches, including in modules with unity builds turned off");
        var targetArgument = new Argument<string?>("target", () => null, "The target whose modules to check (uses .target.cs if not specified)");
        var platformOption = new Option<string?>(["--platform", "-p"], "Target platform");
        var configurationOption = new Option<string>(["--configuration", "-c"], () => "Development", "Build configuration");
        var architectureOption = new Option<string?>(["--arch", "-a"], "Target architecture");
        var moduleOption = new Option<string[]>(["--module", "-m"], "Only check these modules, named with or without the Module suffix (repeatable)") { AllowMultipleArgumentsPerToken = true };
        var allOption = new Option<bool>("--all", "Also check third-party modules, which unity builds leave out unless they opt in");

        command.AddArgument(targetArgument);
        command.AddOption(platformOption);
        command.AddOption(configurationOption);
        command.AddOption(architectureOption);
        command.AddOption(moduleOption);
        command.AddOption(allOption);

        command.SetHandler(async context =>
        {
            context.ExitCode = await ExecuteCheckAsync(
                context.ParseResult.GetValueForArgument(targetArgument),
                context.ParseResult.GetValueForOption(platformOption),
                context.ParseResult.GetValueForOption(configurationOption) ?? "Development",
                context.ParseResult.GetValueForOption(architectureOption),
                context.ParseResult.GetValueForOption(moduleOption) ?? [],
                context.ParseResult.GetValueForOption(allOption),
                Environment.CurrentDirectory);
        });

        return command;
    }

    /// <summary>
    /// Checks the unity batches of a target's modules. Returns 0 when nothing clashes, 1 when something does or the
    /// target cannot be evaluated.
    /// </summary>
    internal static async Task<int> ExecuteCheckAsync(
        string? target,
        string? platform,
        string configuration,
        string? architecture,
        IReadOnlyCollection<string> moduleNames,
        bool includeThirdParty,
        string workingDirectory)
    {
        var targetFile = TargetFileResolver.ResolveTargetFile(target, workingDirectory);
        if (targetFile == null)
        {
            return Fail(string.IsNullOrEmpty(target)
                ? "No target file found. Create a .target.cs file or specify a target."
                : $"Target '{target}' not found.");
        }

        if (!PlatformArguments.TryParsePlatform(platform, out var targetPlatform, out var platformError))
        {
            return Fail(platformError);
        }

        if (!PlatformArguments.TryParseArchitecture(architecture, targetPlatform, out var targetArchitecture, out var architectureError))
        {
            return Fail(architectureError);
        }

        if (!Enum.TryParse<BuildConfiguration>(configuration, ignoreCase: true, out var buildConfiguration))
        {
            return Fail($"Invalid configuration '{configuration}'.");
        }

        var context = new BuildContext
        {
            Platform = targetPlatform,
            Architecture = targetArchitecture,
            Configuration = buildConfiguration,
            ProjectRoot = workingDirectory,
            IntermediateDirectory = Path.Combine(workingDirectory, "Intermediate", BuildFolders.GetFolderName(targetPlatform, targetArchitecture, buildConfiguration)),
            OutputDirectory = Path.Combine(workingDirectory, "Binaries", BuildFolders.GetFolderName(targetPlatform, targetArchitecture, buildConfiguration))
        };

        IReadOnlyList<(ModuleRules Module, TargetRules Target)> compiledModules;
        try
        {
            var rules = await new RuleCompiler(Path.Combine(workingDirectory, "Intermediate", "RuleCache"))
                .CompileRulesAsync(workingDirectory);
            var targets = rules.CreateTargetRules(context);
            var modules = rules.CreateModuleRules(context);
            var selected = TargetFileResolver.SelectTarget(targets, target, targetFile);
            if (selected == null)
            {
                return Fail(string.IsNullOrEmpty(target)
                    ? "No target found."
                    : $"Target '{target}' not found.");
            }

            // Each module is checked once, with the first target in build order that compiles it.
            compiledModules = TargetDependencyResolver.ResolveBuildOrder(selected, targets)
                .SelectMany(buildTarget => ModuleOwnershipResolver.Resolve(buildTarget, targets, modules).CompileModules
                    .Select(module => (Module: module, Target: buildTarget)))
                .DistinctBy(entry => entry.Module.Name)
                .ToList();
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        {
            return Fail(exception.Message);
        }

        var unknownNames = moduleNames
            .Where(name => !compiledModules.Any(entry => MatchesModuleName(name, entry.Module.Name)))
            .ToList();
        if (unknownNames.Count > 0)
        {
            return Fail($"The target compiles no module named {string.Join(", ", unknownNames)}.");
        }

        var results = CheckModules(compiledModules, context, moduleNames, includeThirdParty);
        Report(results);
        return results.Any(result => result.Diagnostics.Count > 0) ? 1 : 0;
    }

    /// <summary>
    /// The outcome of checking one module.
    /// </summary>
    internal sealed record ModuleCheck(
        string ModuleName,
        bool UnityEnabled,
        int BatchCount,
        IReadOnlyList<GraphDiagnostic> Diagnostics);

    /// <summary>
    /// Plans and checks the unity batches of each module. Without <paramref name="moduleNames"/>, modules that use
    /// unity builds and modules that turned them off are checked; third-party modules only with
    /// <paramref name="includeThirdParty"/>.
    /// </summary>
    internal static IReadOnlyList<ModuleCheck> CheckModules(
        IEnumerable<(ModuleRules Module, TargetRules Target)> modules,
        BuildContext context,
        IReadOnlyCollection<string> moduleNames,
        bool includeThirdParty)
    {
        var generator = new UnityBuildGenerator();
        var checker = new UnityCollisionChecker();
        var results = new List<ModuleCheck>();
        foreach (var (module, target) in modules.OrderBy(entry => entry.Module.Name, StringComparer.OrdinalIgnoreCase))
        {
            var unityEnabled = context.UseUnityBuild && ModuleSourceFiles.UsesUnityBuild(module, target);
            var selected = moduleNames.Count > 0
                ? moduleNames.Any(name => MatchesModuleName(name, module.Name))
                : unityEnabled || module.UseUnityBuild == false || (includeThirdParty && module.Type == ModuleType.ThirdParty);
            if (!selected)
            {
                continue;
            }

            var batches = generator.PlanBatches(module, ModuleSourceFiles.Collect(module, target, context))
                .Where(batch => batch.Files.Count > 1)
                .ToList();
            var diagnostics = batches.SelectMany(batch => checker.Check(batch.Name, batch.Files)).ToList();
            results.Add(new ModuleCheck(module.Name, unityEnabled, batches.Count, diagnostics));
        }

        return results;
    }

    /// <summary>
    /// Whether a name given with <c>--module</c> names <paramref name="moduleName"/>, with or without its
    /// <c>Module</c> suffix (<c>Core</c> or <c>CoreModule</c>), ignoring case.
    /// </summary>
    private static bool MatchesModuleName(string requested, string moduleName) =>
        string.Equals(requested, moduleName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(requested + "Module", moduleName, StringComparison.OrdinalIgnoreCase);

    private static void Report(IReadOnlyList<ModuleCheck> results)
    {
        foreach (var result in results)
        {
            var state = result.UnityEnabled ? "unity" : "unity off";
            var color = result.Diagnostics.Count > 0 ? "yellow" : "green";
            AnsiConsole.MarkupLine(
                $"[{color}]{result.ModuleName.EscapeMarkup()}[/] ({state}): {result.BatchCount} batch(es), " +
                $"{result.Diagnostics.Count} clash(es)");
            GraphDiagnosticsWriter.Write(result.Diagnostics, plainText: true);
        }

        var total = results.Sum(result => result.Diagnostics.Count);
        AnsiConsole.MarkupLine(total == 0
            ? $"[green]No unity clashes found in {results.Count} module(s).[/]"
            : $"[yellow]{total} unity clash(es) found in {results.Count(result => result.Diagnostics.Count > 0)} module(s).[/]");
    }

    private static int Fail(string message)
    {
        AnsiConsole.MarkupLine($"[red]Error:[/] {message.EscapeMarkup()}");
        return 1;
    }
}
