// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PlasmaBuild.CLI.Reporting;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Distributed;
using PlasmaBuild.Executors;
using PlasmaBuild.Optimizations;
using PlasmaBuild.Platforms;
using Spectre.Console;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Provides the `build` command for the CLI, which builds targets and modules.
/// </summary>
public static class BuildCommand
{
    /// <summary>
    /// Creates the `build` command with options and handler.
    /// </summary>
    public static Command Create()
    {
        var command = new Command("build", "Build a target and its dependencies");
        
        var targetArgument = new Argument<string?>(
            "target",
            () => null,
            "The target to build (uses .target.cs if not specified)");
        
        var platformOption = new Option<string?>(
            ["--platform", "-p"],
            "Target platform (Windows, Linux, FreeBSD, Android, iOS, Mac, WebAssembly)");
        
        var configOption = new Option<string>(
            ["--configuration", "-c"],
            () => "Development",
            "Build configuration (Debug, Development, Release, Shipping)");
        
        var archOption = new Option<string?>(
            ["--arch", "-a"],
            "Target architecture (x64, x86, ARM64, ARMv7, Wasm32; see platforms list)");
        
        var jobsOption = new Option<int?>(
            ["--jobs", "-j"],
            "Maximum parallel jobs");
        
        var cleanOption = new Option<bool>(
            "--clean",
            "Clean before building");
        
        var distributeOption = new Option<bool>(
            "--distribute",
            "Use the local coordinator's embedded agent");

        var diagnosticsFormatOption = new Option<string>(
            "--diagnostics-format",
            () => "console",
            "Diagnostics output format (console, visualstudio, clang)");
        
        var coordinatorOption = new Option<string?>(
            "--coordinator",
            "Local coordinator address (default: 127.0.0.1:5051)");

        var emitEventsOption = new Option<bool>(
            "--emit-events",
            "Emit machine-readable JSONL build events for GUI integrations");

        var monolithicOption = new Option<bool>(
            "--monolithic",
            "Build the target as one binary that compiles its library dependencies (output in <platform>_<config>_Monolithic)");
        var noUnityOption = new Option<bool>("--no-unity", "Compile each source separately, overriding unity rules");
        var sequentialTargetsOption = new Option<bool>("--sequential-targets", "Build targets one at a time, retaining parallel compilation");

        command.AddArgument(targetArgument);
        command.AddOption(platformOption);
        command.AddOption(configOption);
        command.AddOption(archOption);
        command.AddOption(jobsOption);
        command.AddOption(cleanOption);
        command.AddOption(distributeOption);
        command.AddOption(coordinatorOption);
        command.AddOption(diagnosticsFormatOption);
        command.AddOption(emitEventsOption);
        command.AddOption(monolithicOption);
        command.AddOption(noUnityOption);
        command.AddOption(sequentialTargetsOption);
        var reportOptions = BuildReportOptions.AddTo(command, includeDryRun: true);
        var codeGenerationArguments = CodeGenerationArguments.AddTo(command);
        var executionOptions = new BuildExecutionOptions.Binder(command);

        command.SetHandler(async (context) =>
        {
            var target = context.ParseResult.GetValueForArgument(targetArgument);
            var platform = context.ParseResult.GetValueForOption(platformOption);
            var config = context.ParseResult.GetValueForOption(configOption) ?? "Development";
            var arch = context.ParseResult.GetValueForOption(archOption);
            var jobs = context.ParseResult.GetValueForOption(jobsOption);
            var clean = context.ParseResult.GetValueForOption(cleanOption);
            var distribute = context.ParseResult.FindResultFor(distributeOption) == null
                ? (bool?)null
                : context.ParseResult.GetValueForOption(distributeOption);
            var coordinator = context.ParseResult.GetValueForOption(coordinatorOption);
            var diagnosticsFormat = context.ParseResult.GetValueForOption(diagnosticsFormatOption) ?? "console";
            var emitEvents = context.ParseResult.GetValueForOption(emitEventsOption);
            var monolithic = context.ParseResult.GetValueForOption(monolithicOption);

            var session = reportOptions.CreateSessionOptions(context.ParseResult, "build", emitEvents, diagnosticsFormat, clean);
            context.ExitCode = await BuildSession.RunAsync(session, () => ExecuteBuildAsync(
                target, platform, config, arch, jobs, clean && !session.DryRun, distribute, coordinator, diagnosticsFormat, emitEvents, monolithic,
                context.ParseResult.GetValueForOption(noUnityOption), context.ParseResult.GetValueForOption(sequentialTargetsOption),
                codeGenerationArguments.Parse(context.ParseResult), executionOptions.Read(context)));
        });
        
        return command;
    }
    
    internal static async Task<int> ExecuteBuildAsync(
        string? target,
        string? platform,
        string configuration,
        string? arch,
        int? jobs,
        bool clean,
        bool? distribute,
        string? coordinator,
        string diagnosticsFormat,
        bool emitEvents = false,
        bool monolithic = false,
        bool noUnity = false,
        bool sequentialTargets = false,
        CodeGenerationSettings? codeGeneration = null,
        BuildExecutionOptions? execution = null)
    {
        var stopwatch = Stopwatch.StartNew();
        // Every IDE format (Visual Studio, clang) writes plain diagnostic lines instead of the console UI.
        IdeDiagnostics.Format = IdeDiagnostics.Parse(diagnosticsFormat);
        var useVisualStudioDiagnostics = IdeDiagnostics.Format != DiagnosticsFormat.Console;

        if (!useVisualStudioDiagnostics)
        {
            AnsiConsole.Write(new FigletText("PLASMA").Color(Color.Cyan1));
            AnsiConsole.MarkupLine("[bold]Plasma Build System[/]\n");
        }
        
        var workingDir = Environment.CurrentDirectory;

        // Resolve target
        var targetFile = TargetFileResolver.ResolveTargetFile(target, workingDir);
        if (targetFile == null)
        {
            var message = string.IsNullOrEmpty(target)
                ? "No target file found. Create a .target.cs file or specify a target."
                : $"Target '{target}' not found.";
            WriteError("PB1000", message, useVisualStudioDiagnostics);
            return 1;
        }
        
        // Parse platform
        if (!PlatformArguments.TryParsePlatform(platform, out var targetPlatform, out var platformError))
        {
            WriteError("PB1001", platformError, useVisualStudioDiagnostics);
            return 1;
        }
        
        if (!PlatformArguments.TryParseArchitecture(arch, targetPlatform, out var targetArch, out var architectureError))
        {
            WriteError("PB1009", architectureError, useVisualStudioDiagnostics);
            return 1;
        }

        if (!PlatformArguments.TryParseConfiguration(configuration, out var buildConfig, out var configurationError))
        {
            WriteError("PB1011", configurationError, useVisualStudioDiagnostics);
            return 1;
        }

        if (jobs is < 1)
        {
            WriteError("PB1010", "--jobs must be at least 1.", useVisualStudioDiagnostics);
            return 1;
        }
        
        if (!useVisualStudioDiagnostics)
        {
            AnsiConsole.MarkupLine($"[blue]Target:[/] {Path.GetFileName(targetFile)}");
            AnsiConsole.MarkupLine($"[blue]Platform:[/] {targetPlatform}");
            AnsiConsole.MarkupLine($"[blue]Architecture:[/] {targetArch}");
            AnsiConsole.MarkupLine($"[blue]Configuration:[/] {buildConfig}");
            AnsiConsole.WriteLine();
        }
        else
        {
            WriteMessage($"Building {Path.GetFileNameWithoutExtension(targetFile)} {buildConfig} for {targetPlatform}/{targetArch}");
        }
        
        // Create build context first (needed for rule instantiation). Monolithic builds compile modules with
        // different definitions, so they get their own folders and never mix with the modular build's outputs.
        // A non-default architecture adds its name to the folder (Windows_ARM64_Development).
        var configurationFolder = BuildFolders.GetFolderName(targetPlatform, targetArch, buildConfig);
        var outputFolder = monolithic ? $"{configurationFolder}_Monolithic" : configurationFolder;
        var context = new BuildContext
        {
            Platform = targetPlatform,
            Architecture = targetArch,
            Configuration = buildConfig,
            ProjectRoot = workingDir,
            IntermediateDirectory = Path.Combine(workingDir, "Intermediate", outputFolder),
            OutputDirectory = Path.Combine(workingDir, "Binaries", outputFolder),
            ParallelJobs = jobs ?? Environment.ProcessorCount,
            UseDistributedBuild = distribute == true,
            UseUnityBuild = !noUnity,
            CodeGeneration = codeGeneration ?? CodeGenerationSettings.Default,
            LinkType = monolithic ? LinkType.Monolithic : Core.Platforms.PlatformRegistry.Get(targetPlatform)?.DefaultLinkType ?? LinkType.Default
        };

        if (clean)
        {
            var cleanResult = await CleanCommand.ExecuteCleanAsync(
                target,
                targetPlatform.ToString(),
                buildConfig.ToString());
            if (cleanResult != 0)
            {
                return cleanResult;
            }
        }
        
        // Compile rules
        var ruleCompiler = new RuleCompiler(Path.Combine(workingDir, "Intermediate", "RuleCache"));
        
        CompiledRules? compiledRules = null;
        try
        {
            if (useVisualStudioDiagnostics)
            {
                WriteMessage("Compiling build rules");
                compiledRules = await ruleCompiler.CompileRulesAsync(workingDir);
            }
            else
            {
                await AnsiConsole.Status()
                    .StartAsync("Compiling build rules...", async ctx =>
                    {
                        compiledRules = await ruleCompiler.CompileRulesAsync(workingDir);
                    });
            }
        }
        catch (Exception ex)
        {
            WriteError("PB1002", $"Error compiling rules: {ex.Message}", useVisualStudioDiagnostics);
            return 1;
        }

        if (compiledRules == null)
        {
            WriteError("PB1002", "Build rules did not produce a result.", useVisualStudioDiagnostics);
            return 1;
        }
        
        // Setup platform toolchain
        var sdk = PlatformFactory.GetSDK(targetPlatform);
        if (sdk == null)
        {
            WriteError("PB1003", $"No SDK found for platform {targetPlatform}", useVisualStudioDiagnostics);
            return 1;
        }
        
        var toolchain = PlatformFactory.CreateToolchain(targetPlatform, targetArch);
        if (toolchain == null && targetPlatform == TargetPlatform.WebAssembly)
        {
            WriteError("PB1003", "No Emscripten found for WebAssembly. Install emsdk (https://emscripten.org/docs/getting_started/downloads.html) and set EMSDK to its folder, put emcc on PATH, or set EMSCRIPTEN.", useVisualStudioDiagnostics);
            return 1;
        }

        if (toolchain is PlasmaBuild.Platforms.WebAssembly.EmscriptenToolchain emscripten &&
            PlasmaBuild.Platforms.WebAssembly.EmscriptenSDK.GetVersionWarning(emscripten.SdkInfo) is { } versionWarning)
        {
            WriteWarning("PB1015", versionWarning, useVisualStudioDiagnostics);
        }

        if (toolchain == null)
        {
            WriteError("PB1004", $"Could not create toolchain for {targetPlatform}/{targetArch}", useVisualStudioDiagnostics);
            return 1;
        }

        var unsupportedSettings = toolchain.CommandBuilder.GetUnsupportedSettings(context.CodeGeneration);
        if (unsupportedSettings.Count > 0)
        {
            WriteError("PB1011", string.Join(" ", unsupportedSettings), useVisualStudioDiagnostics);
            return 1;
        }

        // Get targets and modules from compiled rules
        var targets = compiledRules.CreateTargetRules(context);
        var modules = compiledRules.CreateModuleRules(context);
        
        if (!useVisualStudioDiagnostics)
        {
            AnsiConsole.MarkupLine($"[green]Found {targets.Count} target(s), {modules.Count} module(s)[/]");
        }
        else
        {
            WriteMessage($"Found {targets.Count} target(s), {modules.Count} module(s)");
        }
        
        if (modules.Count == 0)
        {
            if (useVisualStudioDiagnostics)
            {
                WriteMessage("No modules to build");
            }
            else
            {
                AnsiConsole.MarkupLine("[yellow]No modules to build.[/]");
            }
            return 0;
        }
        
        var targetRules = TargetFileResolver.SelectTarget(targets, target, targetFile);
        if (targetRules == null)
        {
            var message = string.IsNullOrEmpty(target)
                ? "No target found."
                : $"Target '{target}' not found.";
            WriteError("PB1005", message, useVisualStudioDiagnostics);
            return 1;
        }

        if (monolithic)
        {
            targetRules.LinkType = LinkType.Monolithic;
        }

        IReadOnlyList<TargetRules> targetBuildOrder;
        try
        {
            targetBuildOrder = TargetDependencyResolver.ResolveBuildOrder(targetRules, targets);
        }
        catch (InvalidOperationException ex)
        {
            WriteError("PB1007", ex.Message, useVisualStudioDiagnostics);
            return 1;
        }

        foreach (var buildTarget in targetBuildOrder)
        {
            if (Core.Platforms.PlatformTargetSupport.GetUnsupportedReason(targetPlatform, buildTarget) is { } unsupportedTarget)
            {
                WriteError(Core.Platforms.PlatformTargetSupport.UnsupportedTargetCode, unsupportedTarget, useVisualStudioDiagnostics);
                return 1;
            }
        }

        // The target's MaxParallelActions caps the jobs unless --jobs is given; its EnableDistributedBuild is the default for --distribute.
        jobs = TargetExecutionDefaults.ResolveParallelJobs(jobs, targetRules, Environment.ProcessorCount);
        var distributeBuild = TargetExecutionDefaults.ResolveDistributedBuild(distribute, targetRules);
        toolchain = PlatformFactory.ConfigureForTarget(toolchain, targetRules);

        var digestCalculator = new Sha256DigestCalculator();
        var unityGenerator = new UnityBuildGenerator();
        var graphSession = new GraphBuildSession(digestCalculator, context.ParallelJobs);
        execution ??= BuildExecutionOptions.Default;
        var executorOptions = execution.CreateExecutorOptions(context);
        LoopbackCoordinatorClient? coordinatorClient = null;
        try
        {
            if (distributeBuild) coordinatorClient = new LoopbackCoordinatorClient(coordinator ?? "127.0.0.1:5051");
        }
        catch (Exception exception)
        {
            WriteError("PB1008", exception.Message, useVisualStudioDiagnostics);
            return 1;
        }
        using var coordinatorClientLifetime = coordinatorClient;
        IExecutor executor;
        if (coordinatorClient != null)
        {
            try
            {
                var coordinatorStatus = await coordinatorClient.GetStatusAsync();
                if (coordinatorStatus.ActiveAgents == 0)
                {
                    WriteError("PB1008", "The local coordinator has no active agent.", useVisualStudioDiagnostics);
                    return 1;
                }
                if (useVisualStudioDiagnostics)
                    WriteMessage($"Using local coordinator with {coordinatorStatus.ActiveAgents} active agent(s)");
                else
                    AnsiConsole.MarkupLine($"[green]Using local coordinator with {coordinatorStatus.ActiveAgents} active agent(s)[/]");
            }
            catch (Exception exception)
            {
                WriteError("PB1008", $"Could not connect to the local coordinator: {exception.Message}", useVisualStudioDiagnostics);
                return 1;
            }

            executor = new HybridExecutor(coordinatorClient, new HybridExecutorOptions
            {
                LocalParallelism = jobs ?? Math.Max(1, Environment.ProcessorCount / 2),
                MaxRemoteActions = jobs ?? Math.Max(1, Environment.ProcessorCount),
                UseDynamicExecution = false,
                PreferRemoteForCompilation = true,
                RouteAllProcessActionsToCoordinator = true
            }, executorOptions);
        }
        else
        {
            executor = new ParallelExecutor(jobs, executorOptions);
        }
        executor = execution.Apply(executor);
        executor = BuildSession.Attach(executor, targetBuildOrder, context);

        var totalActions = 0;
        var successfulActions = 0;
        var compiledActions = 0;
        var linkedActions = 0;
        var skippedActions = 0;
        var cachedActions = 0;

        var parallelTargets = !sequentialTargets && targetBuildOrder.Count > 1 && (jobs ?? context.ParallelJobs) > 1;

        async Task<int> BuildTargetAsync(TargetRules buildTarget)
        {
            ModuleOwnershipResolver.Plan buildPlan;
            try
            {
                buildPlan = ModuleOwnershipResolver.Resolve(buildTarget, targets, modules);
            }
            catch (InvalidOperationException ex)
            {
                WriteError("PB1006", ex.Message, useVisualStudioDiagnostics);
                return 1;
            }

            // The scheduler waits for dependencies, so their import
            // libraries already exist on disk here. A shared library only produces an
            // import library when it exports at least one symbol; runtime-loaded plugins
            // that export nothing (e.g. leaf editor plugins) never generate a .lib.
            // Skip those non-existent import libraries instead of failing the link with
            // LNK1104 — a dependent never references their symbols anyway, so the import
            // library is a link-time no-op when present.
            var importLibraries = buildPlan.ImportTargets
                .Select(importTarget => Path.Combine(
                    importTarget.OutputDirectory ?? context.OutputDirectory,
                    toolchain.GetImportLibraryFileName(importTarget.OutputName ?? importTarget.Name, importTarget.Type)))
                .Where(File.Exists)
                .ToList();

            var graphBuilder = new ActionGraphBuilder(context, toolchain, digestCalculator, unityGenerator,
                isolateTargetIntermediates: true)
            {
                Session = graphSession,
                Packagers = PlatformFactory.GetPackagers(targetPlatform),
                AbsorbedTargets = buildPlan.AbsorbedTargets
            };
            var graph = await graphBuilder.BuildAsync(
                buildTarget,
                buildPlan.CompileModules,
                buildPlan.ReferencedModules,
                importLibraries);
            GraphDiagnosticsWriter.Write(graph.Diagnostics, useVisualStudioDiagnostics);

            graph.ComputeDigests(digestCalculator);

            if (emitEvents)
            {
                EmitModulePlanEvents(graph, buildTarget.Name, buildPlan.CompileModules);
                EmitActionPlanEvents(graph, buildTarget.Name);
            }

            if (!useVisualStudioDiagnostics)
            {
                AnsiConsole.MarkupLine($"[green]Created action graph for {buildTarget.Name} with {graph.Actions.Count} actions[/]\n");
            }
            else
            {
                WriteMessage($"Created action graph for {buildTarget.Name} with {graph.Actions.Count} actions");
            }

            if (graph.Actions.Count == 0)
            {
                if (emitEvents)
                {
                    EmitEvent(new
                    {
                        eventType = "targetCompleted",
                        target = buildTarget.Name,
                        success = true,
                        upToDate = true,
                        totalActions = 0,
                        durationMs = 0d
                    });
                }
                if (useVisualStudioDiagnostics)
                {
                    WriteMessage($"{buildTarget.Name} is up to date");
                }
                else
                {
                    AnsiConsole.MarkupLine($"[green]{buildTarget.Name} is up to date.[/]");
                }

                return 0;
            }

            BuildResult result;

            if (useVisualStudioDiagnostics)
            {
                WriteMessage($"Evaluating build actions for {buildTarget.Name}");
                var progress = new SynchronousProgress<BuildProgress>(p =>
                {
                    if (emitEvents)
                    {
                        EmitBuildProgressEvent(p, buildTarget.Name);
                    }
                    if (p.LastResult == null && p.CurrentAction != null)
                    {
                        WriteMessage(GetActionProgressMessage(p.CurrentAction, workingDir));
                    }
                });

                result = await executor.ExecuteAsync(graph, progress);
            }
            else
            {
                result = parallelTargets
                    ? await ExecuteWithLineProgressAsync(executor, graph, buildTarget.Name, emitEvents)
                    : await ExecuteWithConsoleProgressAsync(executor, graph, buildTarget.Name, emitEvents);
            }

            if (emitEvents)
            {
                EmitEvent(new
                {
                    eventType = "targetCompleted",
                    target = buildTarget.Name,
                    success = result.Success,
                    upToDate = false,
                    totalActions = result.TotalActions,
                    successfulActions = result.SuccessfulActions,
                    failedActions = result.FailedActions,
                    skippedActions = result.SkippedActions,
                    cachedActions = result.CachedActions,
                    durationMs = result.TotalDuration.TotalMilliseconds
                });
            }

            if (result.Success && IdeDiagnostics.Format == DiagnosticsFormat.Clang)
            {
                WriteVisualStudioDiagnostics(result);
            }

            if (!result.Success)
            {
                if (useVisualStudioDiagnostics)
                {
                    WriteVisualStudioDiagnostics(result);
                    return 1;
                }

                AnsiConsole.MarkupLine($"[red]{buildTarget.Name.EscapeMarkup()} failed[/]\n");

                foreach (var actionResult in result.ActionResults.Where(r => !r.Success))
                {
                    AnsiConsole.MarkupLine($"[red]Failed:[/] {actionResult.Action.Description.EscapeMarkup()}");
                    AnsiConsole.MarkupLine($"[dim]Command:[/] {actionResult.Action.CommandLine.EscapeMarkup()}");
                    AnsiConsole.MarkupLine($"[dim]Exit code:[/] {actionResult.ExitCode}");

                    if (!string.IsNullOrEmpty(actionResult.StandardOutput))
                    {
                        AnsiConsole.MarkupLine("[dim]stdout:[/] " + actionResult.StandardOutput.EscapeMarkup());
                    }

                    if (!string.IsNullOrEmpty(actionResult.StandardError))
                    {
                        AnsiConsole.MarkupLine("[dim]stderr:[/] " + actionResult.StandardError.EscapeMarkup());
                    }
                }

                return 1;
            }

            Interlocked.Add(ref totalActions, result.TotalActions);
            Interlocked.Add(ref successfulActions, result.SuccessfulActions);
            Interlocked.Add(ref compiledActions, result.ActionResults.Count(action =>
                action.Success && action.Action.Type is ActionType.Compile or ActionType.GeneratePCH));
            Interlocked.Add(ref linkedActions, result.ActionResults.Count(action =>
                action.Success && action.Action.Type is ActionType.Link or ActionType.Archive));
            Interlocked.Add(ref skippedActions, result.SkippedActions);
            Interlocked.Add(ref cachedActions, result.CachedActions);
            return 0;
        }

        IEnumerable<string> OutputResources(TargetRules buildTarget)
        {
            var outputBase = Path.Combine(buildTarget.OutputDirectory ?? context.OutputDirectory,
                buildTarget.OutputName ?? buildTarget.Name);
            return new[] { ".exe", ".dll", ".lib", ".so", ".a", ".dylib", ".pdb", ".exp", ".ilk", ".link.rsp", ".archive.rsp", "" }
                .Select(extension => Path.GetFullPath(outputBase + extension, workingDir))
                .Concat(buildTarget.PreBuildSteps.Concat(buildTarget.PostBuildSteps).SelectMany(step => step.Outputs)
                    .Select(path => Path.GetFullPath(path, workingDir)))
                .Concat(ModuleDirectoryResources(buildTarget));
        }

        // Targets that compile a module with the same settings share its objects, so they must not build at once.
        IEnumerable<string> ModuleDirectoryResources(TargetRules buildTarget)
        {
            var plan = ModuleOwnershipResolver.Resolve(buildTarget, targets, modules);
            return new ActionGraphBuilder(context, toolchain, digestCalculator, unityGenerator, isolateTargetIntermediates: true)
                .GetModuleIntermediateDirectories(buildTarget, plan.CompileModules, plan.ReferencedModules);
        }

        try
        {
            var success = await TargetScheduler.ExecuteAsync(targetRules, targets,
                parallelTargets ? jobs ?? context.ParallelJobs : 1,
                async buildTarget => await BuildSession.TrackTargetAsync(buildTarget, () => BuildTargetAsync(buildTarget)) == 0, OutputResources,
                execution.KeepGoing, execution.CancellationToken);
            if (!success) return 1;
        }
        catch (Exception exception)
        {
            WriteError("PB1006", exception.Message, useVisualStudioDiagnostics);
            return 1;
        }

        stopwatch.Stop();

        if (!useVisualStudioDiagnostics)
        {
            AnsiConsole.WriteLine();
        }

        if (useVisualStudioDiagnostics)
        {
            WriteMessage($"{targetRules.Name} {buildConfig} succeeded ({totalActions} actions, {successfulActions} executed, {compiledActions} compiled, {linkedActions} linked, {skippedActions} skipped, {cachedActions} cached, {stopwatch.Elapsed.TotalSeconds:F2}s)");
            return 0;
        }

        if (totalActions == 0)
        {
            AnsiConsole.MarkupLine("[green]Nothing to build - up to date![/]");
            return 0;
        }

        var table = new Table();
        table.AddColumn("Metric");
        table.AddColumn("Value");

        table.AddRow("Status", "[green]SUCCESS[/]");
        table.AddRow("Total Actions", totalActions.ToString());
        table.AddRow("Executed", successfulActions.ToString());
        table.AddRow("Compiled", compiledActions.ToString());
        table.AddRow("Linked", linkedActions.ToString());
        table.AddRow("Cached", $"[cyan]{cachedActions}[/]");
        table.AddRow("Skipped", skippedActions.ToString());
        table.AddRow("Duration", $"{stopwatch.Elapsed.TotalSeconds:F2}s");

        AnsiConsole.Write(table);
        return 0;
    }

    private static async Task<BuildResult> ExecuteWithConsoleProgressAsync(
        IExecutor executor,
        ActionGraph graph,
        string targetName,
        bool emitEvents)
    {
        if (!Console.IsOutputRedirected)
        {
            return await ExecuteWithInteractiveProgressAsync(executor, graph, targetName, emitEvents);
        }

        return await ExecuteWithLineProgressAsync(executor, graph, targetName, emitEvents);
    }

    private static async Task<BuildResult> ExecuteWithInteractiveProgressAsync(
        IExecutor executor,
        ActionGraph graph,
        string targetName,
        bool emitEvents)
    {
        BuildResult progressResult = null!;
        await AnsiConsole.Progress()
            .AutoClear(false)
            .Columns(
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new SpinnerColumn())
            .StartAsync(async ctx =>
            {
                var buildTask = ctx.AddTask($"[green]Building {targetName}[/]", maxValue: graph.Actions.Count);

                var progress = new Progress<BuildProgress>(p =>
                {
                    if (emitEvents)
                    {
                        EmitBuildProgressEvent(p, targetName);
                    }
                    buildTask.Value = p.CompletedActions;
                    buildTask.Description = $"[green]Building {targetName}[/] ({p.ActiveActions} active)";
                });

                progressResult = await executor.ExecuteAsync(graph, progress);

                buildTask.Value = buildTask.MaxValue;
            });

        return progressResult;
    }

    private static async Task<BuildResult> ExecuteWithLineProgressAsync(
        IExecutor executor,
        ActionGraph graph,
        string targetName,
        bool emitEvents)
    {
        Console.WriteLine($"Building {targetName}...");

        var wroteProgress = false;
        var lastCompletedActions = -1;
        var lastReportTime = DateTimeOffset.MinValue;

        var progressLock = new object();
        var progress = new SynchronousProgress<BuildProgress>(p =>
        {
            lock (progressLock)
            {
                if (emitEvents)
                {
                    EmitBuildProgressEvent(p, targetName);
                }
                var now = DateTimeOffset.UtcNow;
                var isComplete = p.CompletedActions >= p.TotalActions;
                if (p.CompletedActions == lastCompletedActions &&
                    !isComplete &&
                    now - lastReportTime < TimeSpan.FromSeconds(1))
                {
                    return;
                }

                lastCompletedActions = p.CompletedActions;
                lastReportTime = now;
                wroteProgress = true;

                var percent = p.TotalActions > 0
                    ? p.CompletedActions / (double)p.TotalActions * 100.0
                    : 100.0;
                var active = p.ActiveActions > 0 ? $", {p.ActiveActions} active" : string.Empty;
                Console.WriteLine($"{targetName}: {p.CompletedActions}/{p.TotalActions} ({percent:F0}%{active})");
            }
        });

        var result = await executor.ExecuteAsync(graph, progress);

        if (!wroteProgress || lastCompletedActions < result.TotalActions)
        {
            Console.WriteLine($"{targetName}: {result.TotalActions}/{result.TotalActions} (100%)");
        }

        return result;
    }

    private static readonly object EventWriteLock = new();

    private static void EmitModulePlanEvents(
        ActionGraph graph,
        string targetName,
        IReadOnlyList<ModuleRules> modules)
    {
        foreach (var module in modules.DistinctBy(module => module.Name))
        {
            EmitEvent(new
            {
                eventType = "modulePlan",
                target = targetName,
                module = module.Name,
                totalActions = graph.Actions.Count(action => action.ModuleName == module.Name)
            });
        }
    }

    private static void EmitActionPlanEvents(ActionGraph graph, string targetName)
    {
        foreach (var action in graph.Actions)
        {
            EmitEvent(new
            {
                eventType = "actionPlan",
                target = targetName,
                module = string.IsNullOrWhiteSpace(action.ModuleName) ? targetName : action.ModuleName,
                actionId = action.Id,
                action = action.Description,
                actionType = action.Type.ToString(),
                command = action.CommandLine,
                workingDirectory = action.WorkingDirectory,
                inputs = action.Inputs.Select(input => input.Path),
                outputs = action.Outputs.Select(output => output.Path)
            });
        }
    }

    private static void EmitBuildProgressEvent(BuildProgress progress, string targetName)
    {
        if (progress.CurrentAction == null)
        {
            return;
        }

        var moduleName = string.IsNullOrWhiteSpace(progress.CurrentAction.ModuleName)
            ? targetName
            : progress.CurrentAction.ModuleName;
        var result = progress.LastResult;
        var agent = result == null
            ? null
            : result.WasCached
                ? "Local cache"
                : result.WasRemote
                    ? result.RemoteAgentId ?? "Remote agent"
                    : Environment.MachineName;

        EmitEvent(new
        {
            eventType = result == null ? "actionStarted" : "actionCompleted",
            target = targetName,
            module = moduleName,
            actionId = progress.CurrentAction.Id,
            action = progress.CurrentAction.Description,
            actionType = progress.CurrentAction.Type.ToString(),
            completedActions = progress.CompletedActions,
            totalActions = progress.TotalActions,
            activeActions = progress.ActiveActions,
            success = result?.Success,
            cached = result?.WasCached ?? false,
            remote = result?.WasRemote ?? false,
            agent,
            durationMs = result?.Duration.TotalMilliseconds ?? 0d,
            exitCode = result?.ExitCode,
            standardOutput = result == null ? null : TruncateEventText(result.StandardOutput),
            standardError = result == null ? null : TruncateEventText(result.StandardError)
        });
    }

    private static string TruncateEventText(string value) =>
        value.Length <= 8192 ? value : value[..8192] + "\n… output truncated by GUI event stream …";

    private static void EmitEvent(object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        lock (EventWriteLock)
        {
            Console.Out.WriteLine($"@@PB_EVENT@@{json}");
        }
    }

    private static void WriteVisualStudioDiagnostics(BuildResult result) =>
        IdeDiagnostics.WriteActionDiagnostics(IdeDiagnostics.Format, result, Console.Out, Console.Error);

    private static void WriteMessage(string message)
    {
        Console.WriteLine($"PlasmaBuild: {message}");
    }

    private static string GetActionProgressMessage(BuildAction action, string projectRoot)
    {
        if (action.Type == ActionType.Compile && action.Inputs.FirstOrDefault() is { } input)
        {
            var relativePath = Path.GetRelativePath(projectRoot, input.Path);
            return $"Compiling {relativePath}";
        }

        return action.Description;
    }

    private static void WriteWarning(string code, string message, bool useVisualStudioDiagnostics)
    {
        if (useVisualStudioDiagnostics)
        {
            Console.Error.WriteLine(IdeDiagnostics.FormatWarning(IdeDiagnostics.Format, code, message));
        }
        else
        {
            AnsiConsole.MarkupLine($"[yellow]Warning:[/] {message.EscapeMarkup()}");
        }
    }

    private static void WriteError(string code, string message, bool useVisualStudioDiagnostics)
    {
        BuildSession.Current?.RecordError(code, message);
        if (useVisualStudioDiagnostics)
        {
            Console.Error.WriteLine(IdeDiagnostics.FormatError(IdeDiagnostics.Format, code, message));
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {message.EscapeMarkup()}");
        }
    }
}
