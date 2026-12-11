// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.Text.Json;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Emits the evaluated PlasmaBuild project model for graphical tools and integrations.
/// </summary>
public static class InspectCommand
{
    /// <summary>
    /// Version of the JSON document. Version 2 added the <c>resolved</c> objects and the unused rule lists; every
    /// version 1 field is unchanged.
    /// </summary>
    public const int SchemaVersion = 2;

    public static Command Create()
    {
        var command = new Command("inspect", "Inspect workspaces, targets, and modules");
        var platformOption = new Option<string>(
            ["--platform", "-p"],
            () => PlatformFactory.GetHostPlatform().ToString(),
            "Context platform used to evaluate rules");
        var architectureOption = new Option<string>(
            ["--arch", "-a"],
            () => TargetArchitecture.X64.ToString(),
            "Context architecture used to evaluate rules");
        var configurationOption = new Option<string>(
            ["--configuration", "-c"],
            () => BuildConfiguration.Development.ToString(),
            "Context configuration used to evaluate rules");
        var formatOption = new Option<string>(
            "--format",
            () => "json",
            "Output format (json)");

        command.AddOption(platformOption);
        command.AddOption(architectureOption);
        command.AddOption(configurationOption);
        command.AddOption(formatOption);

        command.SetHandler(async context =>
        {
            context.ExitCode = await ExecuteAsync(
                context.ParseResult.GetValueForOption(platformOption)!,
                context.ParseResult.GetValueForOption(architectureOption)!,
                context.ParseResult.GetValueForOption(configurationOption)!,
                context.ParseResult.GetValueForOption(formatOption)!);
        });

        return command;
    }

    private static async Task<int> ExecuteAsync(
        string platformValue,
        string architectureValue,
        string configurationValue,
        string format)
    {
        if (!string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Only JSON output is currently supported.");
            return 1;
        }

        if (!TargetPlatform.TryParse(platformValue, out var platform) ||
            !Enum.TryParse<TargetArchitecture>(architectureValue, true, out var architecture) ||
            !Enum.TryParse<BuildConfiguration>(configurationValue, true, out var configuration))
        {
            Console.Error.WriteLine("Invalid inspection context.");
            return 1;
        }

        var projectRoot = Path.GetFullPath(Environment.CurrentDirectory);
        var buildContext = new BuildContext
        {
            Platform = platform,
            Architecture = architecture,
            Configuration = configuration,
            ProjectRoot = projectRoot,
            OutputDirectory = Path.Combine(projectRoot, "Binaries"),
            IntermediateDirectory = Path.Combine(projectRoot, "Intermediate")
        };

        try
        {
            var compiler = new RuleCompiler(Path.Combine(projectRoot, "Intermediate", "RuleCache"));
            var compiledRules = await compiler.CompileRulesAsync(projectRoot);
            var modules = compiledRules.CreateModuleRules(buildContext);
            var targets = compiledRules.CreateTargetRules(buildContext);
            var workspaces = compiledRules.CreateWorkspaceRules(buildContext);
            var graph = ProjectGraphResolver.Resolve(workspaces, targets, modules);

            var payload = new
            {
                schemaVersion = SchemaVersion,
                projectRoot,
                projectName = new DirectoryInfo(projectRoot).Name,
                context = new
                {
                    platform = platform.ToString(),
                    architecture = architecture.ToString(),
                    configuration = configuration.ToString()
                },
                workspaces = workspaces.OrderBy(workspace => workspace.Name).Select(workspace => new
                {
                    workspace.Name,
                    ruleType = workspace.GetType().Name,
                    rulePath = MakeRelative(projectRoot, workspace.RuleFilePath),
                    targets = workspace.TargetNames,
                    resolved = graph.Workspaces[workspace.Name]
                }),
                targets = targets.OrderBy(target => target.Name).Select(target => new
                {
                    target.Name,
                    ruleType = target.GetType().Name,
                    type = target.Type.ToString(),
                    rulePath = MakeRelative(projectRoot, target.RuleFilePath),
                    supportedPlatforms = target.SupportedPlatforms.Select(value => value.ToString()),
                    modules = target.ExtraModules,
                    targetDependencies = target.TargetDependencies,
                    inferredTargetDependencies = target.InferredTargetDependencies.Select(dependency => new
                    {
                        target = dependency.TargetName,
                        dependency.DependentModule,
                        dependency.Module
                    }),
                    optionalTargetDependencies = target.OptionalTargetDependencies,
                    runtimeTargets = target.RuntimeTargets,
                    target.LaunchModuleName,
                    target.OutputName,
                    target.OutputDirectory,
                    target.UsePCHFiles,
                    target.UseUnityBuild,
                    target.UseIncrementalLinking,
                    target.EnableLTO,
                    resolved = DescribeTarget(graph.Targets[target.Name])
                }),
                modules = modules.OrderBy(module => module.Name).Select(module => new
                {
                    module.Name,
                    ruleType = module.GetType().Name,
                    type = module.Type.ToString(),
                    language = module.Language.ToString(),
                    rulePath = MakeRelative(projectRoot, module.RuleFilePath),
                    module.SourceDirectory,
                    publicDependencies = module.PublicDependencies,
                    privateDependencies = module.PrivateDependencies,
                    runtimeDependencies = module.RuntimeDependencies,
                    publicIncludePaths = module.PublicIncludePaths,
                    privateIncludePaths = module.PrivateIncludePaths,
                    pchUsage = module.PCHUsage.ToString(),
                    module.PrecompiledHeaderFile,
                    module.SharedPCHHeaderFile,
                    cppStandard = module.CppStandard.ToString(),
                    module.Enabled,
                    module.DisabledReason,
                    resolved = graph.Modules[module.Name]
                }),
                unusedTargets = graph.UnusedTargets,
                unusedModules = graph.UnusedModules,
                capabilities = new
                {
                    platforms = PlatformArguments.GetPlatformNames(),
                    architectures = Enum.GetNames<TargetArchitecture>().Where(value => value != nameof(TargetArchitecture.Unknown)),
                    configurations = Enum.GetNames<BuildConfiguration>(),
                    ideGenerators = GenerateCommand.IdeGenerators
                }
            };

            Console.WriteLine(JsonSerializer.Serialize(payload, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,                WriteIndented = true
            }));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static object DescribeTarget(TargetGraph target) => new
    {
        links = target.Links.Select(link => new
        {
            link.Target,
            kind = JsonNamingPolicy.CamelCase.ConvertName(link.Kind.ToString()),
            link.Resolved,
            link.DependentModule,
            link.Module
        }),
        target.BuildOrder,
        target.ModuleClosure,
        target.CompiledModules,
        target.ImportedModules,
        target.AbsorbedTargets,
        target.Error
    };

    private static string? MakeRelative(string projectRoot, string? path)
    {
        return string.IsNullOrWhiteSpace(path)
            ? null
            : Path.GetRelativePath(projectRoot, path).Replace('\\', '/');
    }
}
