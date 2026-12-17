// PlasmaBuild Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Generators;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms;
using Spectre.Console;

namespace PlasmaBuild.CLI.Commands;

public static class GenerateCommand
{
    private static string DefaultIde => OperatingSystem.IsMacOS() ? "xcode" : "vs2022";

    public static Command Create()
    {
        var command = new Command("generate", "Generate project files or build scripts");

        // Subcommands
        command.AddCommand(CreateProjectFilesCommand());
        command.AddCommand(CreateWorkspaceFilesCommand());
        command.AddCommand(CreateCompileCommandsCommand());
        command.AddCommand(CreateListCommand());
        command.AddCommand(CreateModuleCommand());
        command.AddCommand(CreateTargetCommand());

        return command;
    }

    private static Command CreateListCommand()
    {
        var jsonOption = new Option<bool>("--json", "Write the generators as JSON for tools such as the Workbench");
        var command = new Command("list", "List the project file generators and what each writes") { jsonOption };
        command.SetHandler(json =>
        {
            if (json)
            {
                GeneratorCatalog.WriteListJson(
                    Console.Out,
                    GeneratorCatalog.Generators,
                    GeneratorCatalog.GetUnavailableReason,
                    PlatformFactory.GetHostPlatform(),
                    PlatformFactory.GetHostArchitecture());
                return;
            }

            var table = new Table().Border(TableBorder.Rounded);
            table.AddColumn("Generator");
            table.AddColumn("Name");
            table.AddColumn("Writes");
            table.AddColumn("On this machine");

            foreach (var generator in GeneratorCatalog.Generators)
            {
                var unavailableReason = GeneratorCatalog.GetUnavailableReason(generator);
                table.AddRow(
                    generator.Id.EscapeMarkup(),
                    generator.DisplayName.EscapeMarkup(),
                    string.Join(", ", generator.Outputs).EscapeMarkup(),
                    unavailableReason == null ? "[green]available[/]" : $"[dim]{unavailableReason.EscapeMarkup()}[/]");
            }

            AnsiConsole.Write(table);
            AnsiConsole.MarkupLine("\n[dim]{name} is the workspace or target name. Run one with: plasmabuild generate workspace --ide <generator>[/]");
        }, jsonOption);
        return command;
    }

    private static Command CreateCompileCommandsCommand()
    {
        var command = new Command(
            "compile-commands",
            "Generate compile_commands.json for clangd-compatible editors and tools");

        var targetOption = new Option<string?>(
            ["--target", "-t"],
            "Target name or path to .target.cs (default: first target found)");
        var workspaceOption = new Option<string?>(
            ["--workspace", "-w"],
            "Workspace name or path to .workspace.cs");
        var platformOption = new Option<string>(
            ["--platform", "-p"],
            () => PlatformFactory.GetHostPlatform().ToString(),
            "Target platform");
        var configurationOption = new Option<string>(
            ["--configuration", "-c"],
            () => BuildConfiguration.Development.ToString(),
            "Build configuration");
        var architectureOption = new Option<string?>(
            ["--arch", "-a"],
            "Target architecture (default: platform architecture)");
        var outputOption = new Option<string>(
            ["--output", "-o"],
            () => "compile_commands.json",
            "Output file path");

        command.AddOption(targetOption);
        command.AddOption(workspaceOption);
        command.AddOption(platformOption);
        command.AddOption(configurationOption);
        command.AddOption(architectureOption);
        command.AddOption(outputOption);

        command.SetHandler(async context =>
        {
            context.ExitCode = await GenerateCompileCommandsAsync(
                context.ParseResult.GetValueForOption(targetOption),
                context.ParseResult.GetValueForOption(workspaceOption),
                context.ParseResult.GetValueForOption(platformOption)!,
                context.ParseResult.GetValueForOption(configurationOption)!,
                context.ParseResult.GetValueForOption(architectureOption),
                context.ParseResult.GetValueForOption(outputOption)!);
        });

        return command;
    }

    private static async Task<int> GenerateCompileCommandsAsync(
        string? targetName,
        string? workspaceName,
        string platformName,
        string configurationName,
        string? architectureName,
        string outputPath)
    {
        if (targetName != null && workspaceName != null)
        {
            AnsiConsole.MarkupLine("[red]Error:[/] Specify either --target or --workspace, not both.");
            return 1;
        }

        if (!TargetPlatform.TryParse(platformName, out var platform))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {PlatformArguments.DescribeUnknownPlatform(platformName).EscapeMarkup()}");
            return 1;
        }

        if (!Enum.TryParse<BuildConfiguration>(configurationName, ignoreCase: true, out var configuration))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Invalid configuration '{configurationName.EscapeMarkup()}'.");
            return 1;
        }

        var architecture = PlatformFactory.GetDefaultArchitecture(platform);
        if (architectureName != null &&
            (!Enum.TryParse<TargetArchitecture>(architectureName, ignoreCase: true, out architecture) ||
             architecture == TargetArchitecture.Unknown))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Invalid architecture '{architectureName.EscapeMarkup()}'.");
            return 1;
        }

        var workingDir = Environment.CurrentDirectory;
        var context = new BuildContext
        {
            Platform = platform,
            Architecture = architecture,
            Configuration = configuration,
            ProjectRoot = workingDir,
            IntermediateDirectory = Path.Combine(workingDir, "Intermediate", BuildFolders.GetFolderName(platform, architecture, configuration)),
            OutputDirectory = Path.Combine(workingDir, "Binaries", BuildFolders.GetFolderName(platform, architecture, configuration))
        };

        CompiledRules compiledRules;
        try
        {
            var ruleCompiler = new RuleCompiler(Path.Combine(workingDir, "Intermediate", "RuleCache"));
            compiledRules = await RunProgressStepAsync(
                "Compiling build rules...",
                () => ruleCompiler.CompileRulesAsync(workingDir));
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Error compiling rules:[/] {ex.Message.EscapeMarkup()}");
            return 1;
        }

        var toolchain = PlatformFactory.CreateToolchain(platform, architecture);
        if (toolchain == null)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Could not create toolchain for {platform}/{architecture}.");
            return 1;
        }

        var targets = compiledRules.CreateTargetRules(context);
        var modules = compiledRules.CreateModuleRules(context);
        var selectedTargets = new List<TargetRules>();

        try
        {
            if (workspaceName != null)
            {
                var workspaceFile = WorkspaceFileResolver.ResolveWorkspaceFile(workspaceName, workingDir);
                if (workspaceFile == null)
                {
                    AnsiConsole.MarkupLine("[red]Error:[/] No workspace file found.");
                    return 1;
                }

                var workspace = WorkspaceFileResolver.SelectWorkspace(
                    compiledRules.CreateWorkspaceRules(context), workspaceName, workspaceFile);
                if (workspace == null)
                {
                    AnsiConsole.MarkupLine("[red]Error:[/] No workspace found.");
                    return 1;
                }

                selectedTargets.AddRange(WorkspaceModuleResolver.Resolve(workspace, targets, modules).Targets);
            }
            else
            {
                var targetFile = TargetFileResolver.ResolveTargetFile(targetName, workingDir);
                if (targetFile == null)
                {
                    var message = string.IsNullOrEmpty(targetName)
                        ? "No target file found."
                        : $"Target '{targetName.EscapeMarkup()}' not found.";
                    AnsiConsole.MarkupLine($"[red]Error:[/] {message}");
                    return 1;
                }

                var target = TargetFileResolver.SelectTarget(targets, targetName, targetFile);
                if (target == null)
                {
                    var message = string.IsNullOrEmpty(targetName)
                        ? "No target found."
                        : $"Target '{targetName.EscapeMarkup()}' not found.";
                    AnsiConsole.MarkupLine($"[red]Error:[/] {message}");
                    return 1;
                }

                selectedTargets.Add(target);
            }

            var actions = new List<BuildAction>();
            var graphBuilder = new ActionGraphBuilder(context, toolchain, new Sha256DigestCalculator()) { GenerationOnly = true };
            var processedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var selectedTarget in selectedTargets)
            {
                foreach (var buildTarget in TargetDependencyResolver.ResolveBuildOrder(selectedTarget, targets))
                {
                    if (!processedTargets.Add(buildTarget.Name))
                    {
                        continue;
                    }

                    var plan = ModuleOwnershipResolver.Resolve(buildTarget, targets, modules);
                    var importLibraries = plan.ImportTargets.Select(importTarget => Path.Combine(
                        importTarget.OutputDirectory ?? context.OutputDirectory,
                        toolchain.GetImportLibraryFileName(importTarget.OutputName ?? importTarget.Name, importTarget.Type)));

                    actions.AddRange(graphBuilder.Build(
                        buildTarget,
                        plan.CompileModules,
                        plan.ReferencedModules,
                        importLibraries.ToList()).Actions);
                }
            }

            var fullOutputPath = Path.GetFullPath(Path.IsPathRooted(outputPath)
                ? outputPath
                : Path.Combine(workingDir, outputPath));
            var count = await new CompileCommandsGenerator().GenerateAsync(actions, fullOutputPath);

            AnsiConsole.MarkupLine($"[green]Generated {count} compile command(s):[/] {fullOutputPath.EscapeMarkup()}");
            return 0;
        }
        catch (InvalidOperationException ex)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {ex.Message.EscapeMarkup()}");
            return 1;
        }
    }

    private static async Task RunProgressStepAsync(string description, Func<Task> action)
    {
        await AnsiConsole.Progress()
            .AutoClear(false)
            .Columns(
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new SpinnerColumn(Spinner.Known.Line))
            .StartAsync(async ctx =>
            {
                var task = ctx.AddTask(description, maxValue: 100);
                task.Increment(5);
                await action();
                task.Value = 100;
            });
    }

    private static async Task<T> RunProgressStepAsync<T>(string description, Func<Task<T>> action)
    {
        T result = default!;

        await AnsiConsole.Progress()
            .AutoClear(false)
            .Columns(
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new SpinnerColumn(Spinner.Known.Line))
            .StartAsync(async ctx =>
            {
                var task = ctx.AddTask(description, maxValue: 100);
                task.Increment(5);
                result = await action();
                task.Value = 100;
            });

        return result;
    }

    private static Command CreateWorkspaceFilesCommand()
    {
        var command = new Command("workspace", "Generate IDE project files for a workspace");

        var ideOption = new Option<string>(
            ["--ide", "-i"],
            () => DefaultIde,
            "IDE to generate for (vs2019, vs2022, vs2026, vscode, rider, cmake, xcode)");

        var workspaceOption = new Option<string?>(
            ["--workspace", "-w"],
            "Workspace name or path to .workspace.cs (default: first workspace found)");

        command.AddOption(ideOption);
        command.AddOption(workspaceOption);

        command.SetHandler(async (context) =>
        {
            var ide = context.ParseResult.GetValueForOption(ideOption)?.ToLowerInvariant() ?? DefaultIde;
            var workspace = context.ParseResult.GetValueForOption(workspaceOption);

            context.ExitCode = await GenerateWorkspaceFilesAsync(ide, workspace);
        });

        return command;
    }

    private static Command CreateProjectFilesCommand()
    {
        var command = new Command("project", "Generate IDE project files");

        var ideOption = new Option<string>(
            ["--ide", "-i"],
            () => DefaultIde,
            "IDE to generate for (vs2019, vs2022, vs2026, vscode, rider, cmake, xcode)");

        var targetOption = new Option<string?>(
            ["--target", "-t"],
            "Target name or path to .target.cs (default: first target found)");

        command.AddOption(ideOption);
        command.AddOption(targetOption);

        command.SetHandler(async (context) =>
        {
            var ide = context.ParseResult.GetValueForOption(ideOption)?.ToLowerInvariant() ?? DefaultIde;
            var target = context.ParseResult.GetValueForOption(targetOption);

            context.ExitCode = await GenerateProjectFilesAsync(ide, target);
        });

        return command;
    }

    private static async Task<int> GenerateProjectFilesAsync(string ide, string? targetName)
    {
        var workingDir = Environment.CurrentDirectory;

        // A workspace is the complete IDE experience: the main code project,
        // launchers, solution configurations, and virtual folders. Prefer it
        // for the default command so users do not need to know the distinction.
        if (ShouldPreferWorkspace(targetName, workingDir))
        {
            return await GenerateWorkspaceFilesAsync(ide, workspaceName: null);
        }

        AnsiConsole.MarkupLine($"[blue]Generating project files for {ide.EscapeMarkup()}...[/]");

        var targetFile = TargetFileResolver.ResolveTargetFile(targetName, workingDir);
        if (targetFile == null)
        {
            var message = string.IsNullOrEmpty(targetName)
                ? "No target file found. Create a .target.cs file first."
                : $"Target '{targetName.EscapeMarkup()}' not found.";
            AnsiConsole.MarkupLine($"[red]Error:[/] {message}");
            return 1;
        }

        var ruleCompiler = new RuleCompiler(Path.Combine(workingDir, "Intermediate", "RuleCache"));
        CompiledRules compiledRules;

        try
        {
            compiledRules = await RunProgressStepAsync("Compiling build rules...", () => ruleCompiler.CompileRulesAsync(workingDir));
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Error compiling rules:[/] {ex.Message.EscapeMarkup()}");
            return 1;
        }

        // Create a build context for instantiation
        var context = new BuildContext
        {
            Platform = GetGenerationPlatform(ide),
            Architecture = GetGenerationArchitecture(ide),
            Configuration = BuildConfiguration.Development,
            ProjectRoot = workingDir,
            IntermediateDirectory = Path.Combine(workingDir, "Intermediate"),
            OutputDirectory = Path.Combine(workingDir, "Binaries")
        };

        var targets = compiledRules.CreateTargetRules(context);
        var allModules = compiledRules.CreateModuleRules(context);

        if (targets.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]Error:[/] No targets found.");
            return 1;
        }

        var target = TargetFileResolver.SelectTarget(targets, targetName, targetFile);
        if (target == null)
        {
            var message = string.IsNullOrEmpty(targetName)
                ? "No targets found."
                : $"Target '{targetName.EscapeMarkup()}' not found.";
            AnsiConsole.MarkupLine($"[red]Error:[/] {message}");
            return 1;
        }

        IReadOnlyList<ModuleRules> modules;
        try
        {
            modules = TargetModuleResolver.Resolve(target, allModules);
        }
        catch (InvalidOperationException ex)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {ex.Message.EscapeMarkup()}");
            return 1;
        }

        // Generate based on IDE
        switch (ide)
        {
            case "vs2019":
                await GenerateVisualStudioAsync(workingDir, compiledRules, context, target, modules, VisualStudioGenerator.VisualStudioVersion.VS2019);
                break;

            case "vs2022":
                await GenerateVisualStudioAsync(workingDir, compiledRules, context, target, modules, VisualStudioGenerator.VisualStudioVersion.VS2022);
                break;

            case "vs2026":
                await GenerateVisualStudioAsync(workingDir, compiledRules, context, target, modules, VisualStudioGenerator.VisualStudioVersion.VS2026);
                break;

            case "vscode":
                await RunProgressStepAsync("Generating VS Code project files...", () => GenerateVSCodeAsync(workingDir, compiledRules, context, target.Name, (_, configTargets, configModules) =>
                {
                    var configTarget = configTargets.First(t => string.Equals(t.Name, target.Name, StringComparison.OrdinalIgnoreCase));
                    return [new VSCodeTarget { Target = configTarget, Modules = TargetModuleResolver.Resolve(configTarget, configModules) }];
                }));
                break;

            case "cmake":
                await RunProgressStepAsync("Generating CMake project files...", () =>
                    GenerateCMakeAsync(
                        workingDir,
                        compiledRules,
                        context,
                        target,
                        targets,
                        allModules,
                        CMakeBuildBackend.Native));
                break;

            case "rider":
                await RunProgressStepAsync("Generating Rider project files...", () =>
                    GenerateCMakeAsync(
                        workingDir,
                        compiledRules,
                        context,
                        target,
                        targets,
                        allModules,
                        CMakeBuildBackend.PlasmaBuild));
                AnsiConsole.MarkupLine("[dim]Rider uses CMake for indexing and PlasmaBuild for compilation[/]");
                break;

            case "xcode":
                return await GenerateXcodeAsync(workingDir, compiledRules, target.Name, (_, configTargets, _) =>
                    configTargets.Where(t => string.Equals(t.Name, target.Name, StringComparison.OrdinalIgnoreCase)).ToList());

            default:
                AnsiConsole.MarkupLine($"[red]Error:[/] Unknown IDE '{ide.EscapeMarkup()}'");
                AnsiConsole.MarkupLine("[dim]Supported: vs2019, vs2022, vs2026, vscode, cmake, rider, xcode[/]");
                return 1;
        }

        return 0;
    }

    /// <summary>
    /// IDEs <c>generate project-files</c> and <c>generate workspace-files</c> support.
    /// </summary>
    internal static readonly IReadOnlyList<string> IdeGenerators = ["vs2019", "vs2022", "vs2026", "vscode", "rider", "cmake", "xcode"];

    private static TargetPlatform GetGenerationPlatform(string ide) => GetGenerationPlatform(ide, PlatformFactory.GetHostPlatform());

    private static TargetArchitecture GetGenerationArchitecture(string ide) => GetGenerationArchitecture(ide, PlatformFactory.GetHostArchitecture());

    // Project generators evaluate rules for the platform they describe. Visual Studio describes the Windows build and
    // Xcode the Mac one; CMake, Rider and VS Code describe the build of the machine they run on. Rules for another
    // platform (such as the DXC download for Windows) must not run for them.
    internal static TargetPlatform GetGenerationPlatform(string ide, TargetPlatform hostPlatform) => ide switch
    {
        "vs2019" or "vs2022" or "vs2026" => TargetPlatform.Windows,
        "xcode" => TargetPlatform.Mac,
        _ => hostPlatform == TargetPlatform.Unknown ? TargetPlatform.Windows : hostPlatform
    };

    internal static TargetArchitecture GetGenerationArchitecture(string ide, TargetArchitecture hostArchitecture) => ide switch
    {
        "vs2019" or "vs2022" or "vs2026" => TargetArchitecture.X64,
        "xcode" => hostArchitecture == TargetArchitecture.X64 ? TargetArchitecture.X64 : TargetArchitecture.ARM64,
        _ => hostArchitecture is TargetArchitecture.X64 or TargetArchitecture.ARM64 ? hostArchitecture : TargetArchitecture.X64
    };

    internal static bool ShouldPreferWorkspace(string? targetName, string workingDirectory) =>
        targetName is null &&
        WorkspaceFileResolver.ResolveWorkspaceFile(workspace: null, workingDirectory) is not null;

    private static async Task<int> GenerateWorkspaceFilesAsync(string ide, string? workspaceName)
    {
        var workingDir = Environment.CurrentDirectory;

        AnsiConsole.MarkupLine($"[blue]Generating workspace files for {ide.EscapeMarkup()}...[/]");

        var workspaceFile = WorkspaceFileResolver.ResolveWorkspaceFile(workspaceName, workingDir);
        if (workspaceFile == null)
        {
            AnsiConsole.MarkupLine("[red]Error:[/] No workspace file found. Create a .workspace.cs file first.");
            return 1;
        }

        var ruleCompiler = new RuleCompiler(Path.Combine(workingDir, "Intermediate", "RuleCache"));
        CompiledRules compiledRules;

        try
        {
            compiledRules = await RunProgressStepAsync("Compiling workspace build rules...", () => ruleCompiler.CompileRulesAsync(workingDir));
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Error compiling rules:[/] {ex.Message.EscapeMarkup()}");
            return 1;
        }

        var context = new BuildContext
        {
            Platform = GetGenerationPlatform(ide),
            Architecture = GetGenerationArchitecture(ide),
            Configuration = BuildConfiguration.Development,
            ProjectRoot = workingDir,
            IntermediateDirectory = Path.Combine(workingDir, "Intermediate"),
            OutputDirectory = Path.Combine(workingDir, "Binaries")
        };

        var workspaces = compiledRules.CreateWorkspaceRules(context);
        var targets = compiledRules.CreateTargetRules(context);
        var allModules = compiledRules.CreateModuleRules(context);

        if (workspaces.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]Error:[/] No workspaces found.");
            return 1;
        }

        var workspace = WorkspaceFileResolver.SelectWorkspace(workspaces, workspaceName, workspaceFile);
        if (workspace == null)
        {
            AnsiConsole.MarkupLine("[red]Error:[/] No workspace found.");
            return 1;
        }

        WorkspaceModuleResolution resolution;
        try
        {
            resolution = WorkspaceModuleResolver.Resolve(workspace, targets, allModules);
        }
        catch (InvalidOperationException ex)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {ex.Message.EscapeMarkup()}");
            return 1;
        }

        switch (ide)
        {
            case "vs2019":
                await GenerateVisualStudioWorkspaceAsync(workingDir, compiledRules, context, workspace, resolution, VisualStudioGenerator.VisualStudioVersion.VS2019);
                break;

            case "vs2022":
                await GenerateVisualStudioWorkspaceAsync(workingDir, compiledRules, context, workspace, resolution, VisualStudioGenerator.VisualStudioVersion.VS2022);
                break;

            case "vs2026":
                await GenerateVisualStudioWorkspaceAsync(workingDir, compiledRules, context, workspace, resolution, VisualStudioGenerator.VisualStudioVersion.VS2026);
                break;

            case "vscode":
                await RunProgressStepAsync("Generating VS Code workspace files...", () => GenerateVSCodeAsync(workingDir, compiledRules, context, workspace.Name, (configContext, configTargets, configModules) =>
                {
                    var configWorkspace = compiledRules.CreateWorkspaceRules(configContext)
                        .First(w => string.Equals(w.Name, workspace.Name, StringComparison.OrdinalIgnoreCase));
                    var configResolution = WorkspaceModuleResolver.Resolve(configWorkspace, configTargets, configModules);
                    return configResolution.Targets
                        .Select(t => new VSCodeTarget { Target = t, Modules = configResolution.ModulesByTargetName[t.Name] })
                        .ToList();
                }));
                break;

            case "cmake":
                await RunProgressStepAsync("Generating CMake workspace files...", () =>
                    GenerateCMakeWorkspaceAsync(
                        workingDir,
                        compiledRules,
                        context,
                        workspace,
                        resolution,
                        targets,
                        allModules,
                        CMakeBuildBackend.Native));
                break;

            case "rider":
                await RunProgressStepAsync("Generating Rider workspace files...", () =>
                    GenerateCMakeWorkspaceAsync(
                        workingDir,
                        compiledRules,
                        context,
                        workspace,
                        resolution,
                        targets,
                        allModules,
                        CMakeBuildBackend.PlasmaBuild));
                AnsiConsole.MarkupLine("[dim]Rider uses CMake for indexing and PlasmaBuild for compilation[/]");
                break;

            case "xcode":
                return await GenerateXcodeAsync(workingDir, compiledRules, workspace.Name, (configContext, configTargets, configModules) =>
                {
                    var configWorkspace = compiledRules.CreateWorkspaceRules(configContext)
                        .First(w => string.Equals(w.Name, workspace.Name, StringComparison.OrdinalIgnoreCase));
                    // The workspace's own targets first, so its main target is the scheme Xcode opens with.
                    return WorkspaceModuleResolver.Resolve(configWorkspace, configTargets, configModules).Targets
                        .OrderBy(t => configWorkspace.TargetNames.FindIndex(n => string.Equals(n, t.Name, StringComparison.OrdinalIgnoreCase)) is var i && i >= 0 ? i : int.MaxValue)
                        .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                });

            default:
                AnsiConsole.MarkupLine($"[red]Error:[/] Unknown IDE '{ide.EscapeMarkup()}'");
                AnsiConsole.MarkupLine("[dim]Supported: vs2019, vs2022, vs2026, vscode, cmake, rider, xcode[/]");
                return 1;
        }

        return 0;
    }

    private static async Task<int> GenerateXcodeAsync(
        string projectRoot,
        CompiledRules compiledRules,
        string name,
        Func<BuildContext, IReadOnlyList<TargetRules>, IReadOnlyList<ModuleRules>, IReadOnlyList<TargetRules>> selectTargets)
    {
        string workspacePath;
        try
        {
            workspacePath = await RunProgressStepAsync("Generating Xcode workspace...", () =>
                XcodeProjectBuilder.GenerateAsync(projectRoot, compiledRules, name, selectTargets));
        }
        catch (InvalidOperationException ex)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {ex.Message.EscapeMarkup()}");
            return 1;
        }

        AnsiConsole.MarkupLine($"[green]✓[/] Generated Xcode workspace: {workspacePath.EscapeMarkup()}");
        AnsiConsole.MarkupLine("[dim]  • One scheme per target; builds run PlasmaBuild for macOS[/]");
        AnsiConsole.MarkupLine("[dim]  • Project files in: Intermediate/ProjectFiles/Xcode/[/]");
        return 0;
    }

    private static async Task GenerateVisualStudioAsync(
        string projectRoot,
        CompiledRules compiledRules,
        BuildContext context,
        TargetRules target,
        IReadOnlyList<ModuleRules> modules,
        VisualStudioGenerator.VisualStudioVersion version)
    {
        var generator = new VisualStudioGenerator(projectRoot, version, CliInvocationResolver.Resolve());

        await RunProgressStepAsync("Generating Visual Studio solution...", () => generator.GenerateAsync(compiledRules, context, target, modules));

        var solutionExtension = version == VisualStudioGenerator.VisualStudioVersion.VS2026 ? "slnx" : "sln";
        var solutionPath = Path.Combine(projectRoot, $"{target.Name}.{solutionExtension}");
        AnsiConsole.MarkupLine($"[green]✓[/] Generated Visual Studio solution: {solutionPath.EscapeMarkup()}");

        var projectCount = modules.Count;
        AnsiConsole.MarkupLine($"[dim]  • {projectCount} project(s) generated[/]");
        AnsiConsole.MarkupLine($"[dim]  • Project files in: Intermediate/ProjectFiles/[/]");
    }

    private static async Task GenerateVisualStudioWorkspaceAsync(
        string projectRoot,
        CompiledRules compiledRules,
        BuildContext context,
        WorkspaceRules workspace,
        WorkspaceModuleResolution resolution,
        VisualStudioGenerator.VisualStudioVersion version)
    {
        var generator = new VisualStudioGenerator(projectRoot, version, CliInvocationResolver.Resolve());

        await RunProgressStepAsync("Generating Visual Studio workspace solution...", () => generator.GenerateAsync(
            compiledRules,
            context,
            workspace,
            resolution.Targets,
            resolution.Modules,
            resolution.ModulesByTargetName));

        var solutionExtension = version == VisualStudioGenerator.VisualStudioVersion.VS2026 ? "slnx" : "sln";
        var solutionPath = Path.Combine(projectRoot, $"{workspace.Name}.{solutionExtension}");
        AnsiConsole.MarkupLine($"[green]✓[/] Generated Visual Studio workspace solution: {solutionPath.EscapeMarkup()}");
        AnsiConsole.MarkupLine($"[dim]  • {resolution.Targets.Count} target(s)[/]");
        AnsiConsole.MarkupLine("[dim]  • 1 workspace project generated[/]");
        AnsiConsole.MarkupLine($"[dim]  • {resolution.Modules.Count} module(s) visible in the workspace project[/]");
        AnsiConsole.MarkupLine($"[dim]  • Project files in: Intermediate/ProjectFiles/[/]");
    }

    private static async Task GenerateVSCodeAsync(
        string projectRoot,
        CompiledRules compiledRules,
        BuildContext context,
        string name,
        Func<BuildContext, IReadOnlyList<TargetRules>, IReadOnlyList<ModuleRules>, IReadOnlyList<VSCodeTarget>> selectTargets)
    {
        var workspacePath = await VSCodeProjectBuilder.GenerateAsync(projectRoot, compiledRules, name, context, selectTargets);

        AnsiConsole.MarkupLine("[green]✓[/] Generated VS Code configuration in .vscode/");
        AnsiConsole.MarkupLine($"[dim]  • {Path.GetFileName(workspacePath).EscapeMarkup()} (Workspace, created once)[/]");
        AnsiConsole.MarkupLine("[dim]  • c_cpp_properties.json (IntelliSense per configuration)[/]");
        AnsiConsole.MarkupLine("[dim]  • tasks.json (Build tasks)[/]");
        AnsiConsole.MarkupLine("[dim]  • launch.json (Debug configurations)[/]");
        AnsiConsole.MarkupLine("[dim]  • Entries you added to these files are kept[/]");
    }

    private static async Task GenerateCMakeAsync(
        string projectRoot,
        CompiledRules compiledRules,
        BuildContext context,
        TargetRules target,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules,
        CMakeBuildBackend buildBackend)
    {
        var generator = new CMakeGenerator(projectRoot, buildBackend);
        await generator.GenerateAsync(target.Name, context, [target], allTargets, allModules,
            CreateCMakeConfigurationRules(compiledRules, context));

        AnsiConsole.MarkupLine("[green]✓[/] Generated CMakeLists.txt");
        AnsiConsole.MarkupLine($"[dim]  • {allModules.Count} module rule(s) available[/]");
        AnsiConsole.MarkupLine(buildBackend == CMakeBuildBackend.PlasmaBuild
            ? "[dim]  • CMake code model + PlasmaBuild build targets[/]"
            : "[dim]  • Use: cmake -B build && cmake --build build[/]");
    }

    // One CMake project describes every configuration, so the rules are evaluated for each and the settings that differ
    // are emitted for their configuration.
    internal static IReadOnlyDictionary<BuildConfiguration, CMakeConfigurationRules> CreateCMakeConfigurationRules(
        CompiledRules compiledRules,
        BuildContext context) =>
        Enum.GetValues<BuildConfiguration>().ToDictionary(
            configuration => configuration,
            configuration =>
            {
                var configurationContext = CreateConfigurationContext(context, configuration);
                return new CMakeConfigurationRules
                {
                    Targets = compiledRules.CreateTargetRules(configurationContext),
                    Modules = compiledRules.CreateModuleRules(configurationContext)
                };
            });

    /// <summary>
    /// Context of one configuration of a generated project, with the intermediate and output folders the build uses.
    /// </summary>
    internal static BuildContext CreateConfigurationContext(BuildContext context, BuildConfiguration configuration) => new()
    {
        Platform = context.Platform,
        Architecture = context.Architecture,
        Configuration = configuration,
        ProjectRoot = context.ProjectRoot,
        IntermediateDirectory = Path.Combine(context.ProjectRoot, "Intermediate", BuildFolders.GetFolderName(context.Platform, context.Architecture, configuration)),
        OutputDirectory = Path.Combine(context.ProjectRoot, "Binaries", BuildFolders.GetFolderName(context.Platform, context.Architecture, configuration))
    };

    private static async Task GenerateCMakeWorkspaceAsync(
        string projectRoot,
        CompiledRules compiledRules,
        BuildContext context,
        WorkspaceRules workspace,
        WorkspaceModuleResolution resolution,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules,
        CMakeBuildBackend buildBackend)
    {
        var generator = new CMakeGenerator(projectRoot, buildBackend);
        await generator.GenerateAsync(
            workspace.Name,
            context,
            resolution.Targets,
            allTargets,
            allModules,
            CreateCMakeConfigurationRules(compiledRules, context));

        AnsiConsole.MarkupLine("[green]✓[/] Generated workspace CMakeLists.txt");
        AnsiConsole.MarkupLine($"[dim]  • {resolution.Targets.Count} workspace target(s)[/]");
        AnsiConsole.MarkupLine($"[dim]  • {resolution.Modules.Count} module(s) configured[/]");
        AnsiConsole.MarkupLine(buildBackend == CMakeBuildBackend.PlasmaBuild
            ? "[dim]  • CMake code model + PlasmaBuild build targets[/]"
            : "[dim]  • Use: cmake -B build && cmake --build build[/]");
    }

    private static Command CreateModuleCommand()
    {
        var command = new Command("module", "Generate a new module");

        var nameArgument = new Argument<string>(
            "name",
            "The name of the module");

        var typeOption = new Option<string>(
            ["--type", "-t"],
            () => "Runtime",
            "Module type (Runtime, Editor, ThirdParty, Plugin, Test)");

        var pathOption = new Option<string?>(
            ["--path", "-p"],
            "Directory to create the module in");

        command.AddArgument(nameArgument);
        command.AddOption(typeOption);
        command.AddOption(pathOption);

        command.SetHandler(async (context) =>
        {
            var name = context.ParseResult.GetValueForArgument(nameArgument);
            var type = context.ParseResult.GetValueForOption(typeOption) ?? "Runtime";
            var path = context.ParseResult.GetValueForOption(pathOption) ??
                       Path.Combine(Environment.CurrentDirectory, "Source", name);

            context.ExitCode = await GenerateModuleAsync(name, type, path);
        });

        return command;
    }

    private static Command CreateTargetCommand()
    {
        var command = new Command("target", "Generate a new target");

        var nameArgument = new Argument<string>(
            "name",
            "The name of the target");

        var typeOption = new Option<string>(
            ["--type", "-t"],
            () => "Executable",
            "Target type (Executable, SharedLibrary, StaticLibrary, HeaderOnly)");

        command.AddArgument(nameArgument);
        command.AddOption(typeOption);

        command.SetHandler(async (context) =>
        {
            var name = context.ParseResult.GetValueForArgument(nameArgument);
            var type = context.ParseResult.GetValueForOption(typeOption) ?? "Executable";

            context.ExitCode = await GenerateTargetAsync(name, type);
        });

        return command;
    }

    private static async Task<int> GenerateModuleAsync(string name, string type, string path)
    {
        AnsiConsole.MarkupLine($"[blue]Generating module '{name.EscapeMarkup()}'...[/]");

        // Create directory structure
        Directory.CreateDirectory(path);
        Directory.CreateDirectory(Path.Combine(path, "Public"));
        Directory.CreateDirectory(Path.Combine(path, "Private"));

        // Create module rules file
        var moduleContent = $$"""
            // {{name}} Module Build Rules

            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;

            public class {{name}}Module : ModuleRules
            {
                public {{name}}Module(BuildContext context) : base(context)
                {
                    Type = ModuleType.{{type}};
                    SourceDirectory = "Source/{{name}}";

                    PublicIncludePaths.Add("Public");
                    PrivateIncludePaths.Add("Private");

                    // Add your dependencies here
                    // PublicDependencies.Add("Core");

                    // Add your definitions here
                    // PublicDefinitions.Add("MY_DEFINE=1");

                    // Compiler settings
                    CppStandard = CppStandard.Cpp20;
                    EnableExceptions = true;
                    EnableRTTI = false;
                }
            }
            """;

        await File.WriteAllTextAsync(Path.Combine(path, $"{name}.module.cs"), moduleContent);

        // Create a basic header file
        var headerContent = $$"""
            // {{name}} Module

            #pragma once

            // Public API header for {{name}} module
            """;

        await File.WriteAllTextAsync(Path.Combine(path, "Public", $"{name}.h"), headerContent);

        // Create a basic source file
        var sourceContent = $$"""
            // {{name}} Module

            #include "{{name}}.h"

            // Implementation
            """;

        await File.WriteAllTextAsync(Path.Combine(path, "Private", $"{name}.cpp"), sourceContent);

        AnsiConsole.MarkupLine($"[green]✓[/] Created module at {path.EscapeMarkup()}");
        AnsiConsole.MarkupLine("  - [dim]Public/[/] (public headers)");
        AnsiConsole.MarkupLine("  - [dim]Private/[/] (implementation)");
        AnsiConsole.MarkupLine($"  - [dim]{name.EscapeMarkup()}.module.cs[/] (build rules)");

        return 0;
    }

    private static async Task<int> GenerateTargetAsync(string name, string type)
    {
        AnsiConsole.MarkupLine($"[blue]Generating target '{name.EscapeMarkup()}'...[/]");

        var targetContent = $$"""
            // {{name}} Target Build Rules

            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;

            public class {{name}}Target : TargetRules
            {
                public {{name}}Target(BuildContext context) : base(context)
                {
                    Type = TargetType.{{type}};

                    // Supported platforms
                    SupportedPlatforms.Add(TargetPlatform.Windows);
                    SupportedPlatforms.Add(TargetPlatform.Linux);
                    SupportedPlatforms.Add(TargetPlatform.Mac);

                    // Build settings
                    UsePCHFiles = true;
                    UseUnityBuild = true;

                    // Enable LTO for shipping builds
                    ConfigureForConfiguration(BuildConfiguration.Shipping, () =>
                    {
                        EnableLTO = true;
                    });

                    // Add your modules here
                    // ExtraModules.Add("{{name}}");
                }
            }
            """;

        var targetPath = Path.Combine(Environment.CurrentDirectory, $"{name}.target.cs");
        await File.WriteAllTextAsync(targetPath, targetContent);

        AnsiConsole.MarkupLine($"[green]✓[/] Created target at {targetPath.EscapeMarkup()}");

        return 0;
    }
}
