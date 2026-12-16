// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Builds an action graph from module and target rules.
/// </summary>
public sealed partial class ActionGraphBuilder
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly BuildContext _context;
    private readonly IToolchain _toolchain;
    private readonly IToolCommandBuilder _commandBuilder;
    private readonly IDigestCalculator _digestCalculator;
    private BuildInputSnapshot _inputSnapshot;
    private readonly GraphBuildSession? _session;
    private readonly IUnityBuildProvider? _unityBuildProvider;
    private readonly bool _isolateTargetIntermediates;
    private string _intermediateDirectory;
    private string _actionIdPrefix = "";
    private int _actionCounter;
    private Dictionary<string, ModuleRules> _moduleDict = new();
    // Headers and sources the compiler reported for each object in the previous build, by object path.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<string>> _reportedDependencies =
        new(PathComparer);

    public ActionGraphBuilder(BuildContext context, IToolchain toolchain, IDigestCalculator digestCalculator,
        IUnityBuildProvider? unityBuildProvider = null, bool isolateTargetIntermediates = false)
    {
        _context = context;
        _toolchain = toolchain;
        _commandBuilder = toolchain.CommandBuilder;
        _digestCalculator = digestCalculator;
        _inputSnapshot = new BuildInputSnapshot(digestCalculator, context.ParallelJobs);
        _unityBuildProvider = unityBuildProvider;
        _isolateTargetIntermediates = isolateTargetIntermediates;
        _intermediateDirectory = context.IntermediateDirectory;
    }

    /// <summary>
    /// Builds graphs only to read their commands, for project generators (compile databases, IDE projects).
    /// Nothing that a real build reads is written: tool arguments stay inline in each action's command line
    /// instead of response files, the PCH translation unit is not written, and inputs are not hashed. Such a
    /// graph must not be executed.
    /// </summary>
    public bool GenerationOnly { get; init; }

    /// <summary>
    /// The build invocation's shared state. Every target graph of one build should use the same session so that
    /// files are listed, checked and hashed once per build instead of once per target.
    /// </summary>
    public GraphBuildSession? Session
    {
        get => _session;
        init
        {
            _session = value;
            if (value != null)
            {
                _inputSnapshot = value.Snapshot;
            }
        }
    }

    /// <summary>
    /// Builds an action graph for the given target and its full module closure.
    /// All modules are compiled into the target (no import-library substitution).
    /// </summary>
    public ActionGraph Build(TargetRules target, IReadOnlyList<ModuleRules> modules)
    {
        return Build(target, modules, modules, []);
    }

    /// <summary>
    /// Builds an action graph asynchronously while preserving the synchronous API.
    /// Input discovery and hashing use the build context's parallel job limit.
    /// </summary>
    public Task<ActionGraph> BuildAsync(
        TargetRules target,
        IReadOnlyList<ModuleRules> modules,
        CancellationToken ct = default)
    {
        return BuildAsync(target, modules, modules, [], ct);
    }

    /// <summary>
    /// Builds an action graph asynchronously for a target and its resolved module plan.
    /// </summary>
    public Task<ActionGraph> BuildAsync(
        TargetRules target,
        IReadOnlyList<ModuleRules> compileModules,
        IReadOnlyList<ModuleRules> referencedModules,
        IReadOnlyList<string> importLibraries,
        CancellationToken ct = default)
    {
        return Task.Run(
            () => Build(target, compileModules, referencedModules, importLibraries),
            ct);
    }

    /// <summary>
    /// Builds an action graph for the given target.
    /// </summary>
    /// <param name="target">The target to build.</param>
    /// <param name="compileModules">
    /// Modules whose objects are compiled into this target. Modules provided by a
    /// dependent library target are excluded and supplied via <paramref name="importLibraries"/>.
    /// </param>
    /// <param name="referencedModules">
    /// The full module closure (compiled plus imported) used for include path and
    /// preprocessor definition resolution.
    /// </param>
    /// <param name="importLibraries">
    /// Import libraries of dependent library targets to link into this target.
    /// </param>
    public ActionGraph Build(
        TargetRules target,
        IReadOnlyList<ModuleRules> compileModules,
        IReadOnlyList<ModuleRules> referencedModules,
        IReadOnlyList<string> importLibraries)
    {
        // A module can be compiled by multiple targets with different definitions. Its objects and compiler
        // sidecars (PCH, response, dependency and state files) are keyed by its compile settings, so targets that
        // compile it differently cannot overwrite each other's files; target-level state stays under the target.
        _intermediateDirectory = _isolateTargetIntermediates
            ? Path.Combine(_context.IntermediateDirectory, "Targets", target.Name)
            : _context.IntermediateDirectory;
        _actionIdPrefix = _isolateTargetIntermediates ? target.Name + ":" : "";
        var graph = new ActionGraph();
        var moduleOutputs = new Dictionary<string, List<FileItem>>();
        var moduleCompileActions = new Dictionary<string, List<BuildAction>>();
        var preBuildActions = BuildStepActions(graph, target.Name, target.PreBuildSteps, "pre");

        // Build module dictionary from the full closure so include paths and public
        // definitions of imported (non-compiled) dependencies still resolve.
        _moduleDict = referencedModules.ToDictionary(m => m.Name);

        // Compile only the modules owned by this target, in dependency order. Modules' compile actions do not
        // depend on each other, so their graphs are built in parallel; action ids are numbered per module so
        // they stay the same from build to build.
        var orderedModules = TopologicalSortModules(compileModules);
        var moduleResults = new (List<FileItem> ObjectFiles, List<BuildAction> Actions)[orderedModules.Count];
        Parallel.For(
            0,
            orderedModules.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _context.ParallelJobs) },
            index => moduleResults[index] = BuildModuleActions(graph, orderedModules[index], target, moduleOutputs));

        for (var index = 0; index < orderedModules.Count; index++)
        {
            moduleOutputs[orderedModules[index].Name] = moduleResults[index].ObjectFiles;
            moduleCompileActions[orderedModules[index].Name] = moduleResults[index].Actions;
        }

        // Create link action for the target
        BuildLinkAction(graph, target, orderedModules, importLibraries, moduleOutputs, moduleCompileActions);
        BuildStagingActions(graph, target, orderedModules);

        PreBuildStepDependencies.Add(graph, preBuildActions, _reportedDependencies, _context.ProjectRoot);
        BuildPostBuildStepActions(graph, target.Name, target.PostBuildSteps);
        BuildPackageActions(graph, target, orderedModules, importLibraries);

        // Compute priorities for scheduling
        graph.ComputePriorities();

        return graph;
    }

    private List<BuildAction> BuildStepActions(
        ActionGraph graph,
        string targetName,
        IReadOnlyList<BuildStep> steps,
        string phase)
    {
        var actions = new List<BuildAction>();

        for (var stepIndex = 0; stepIndex < steps.Count; stepIndex++)
        {
            var step = steps[stepIndex];
            var actionId = GenerateActionId();

            var environment = new Dictionary<string, string>(_toolchain.Environment);
            foreach (var (key, value) in step.Environment)
            {
                environment[key] = value;
            }

            var inputFiles = step.Inputs.Select(path => new FileItem { Path = path }).ToList();
            if (step.Outputs.Count > 0)
            {
                var inputContent = string.Join(
                    "\n",
                    step.Inputs.OrderBy(path => path, PathComparer).Select(path =>
                        File.Exists(path) ? $"{Path.GetFullPath(path)}|{GetFileDigest(path)}" : $"{path}|missing"));
                var environmentContent = string.Join(
                    "\n",
                    environment.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"));
                var statePath = Path.Combine(
                    _intermediateDirectory,
                    "BuildSteps",
                    $"{targetName}.{phase}.{stepIndex}.inputs.state");
                inputFiles.Add(WriteContentState(
                    statePath,
                    _digestCalculator.ComputeDigest(
                        $"build-step-v1\n{step.Command}\n{step.WorkingDirectory}\n{environmentContent}\n{inputContent}").ToString()));
            }

            var action = new BuildAction
            {
                Id = actionId,
                Type = ActionType.Custom,
                Description = step.Description,
                CommandLine = step.Command,
                ManagedAction = step.ManagedAction,
                WorkingDirectory = step.WorkingDirectory ?? _context.ProjectRoot,
                Inputs = inputFiles,
                // An output-less hook is deliberately always-run, but it must not
                // manufacture a missing dependency output that makes every compile
                // action stale. Code-generation steps should declare their real
                // outputs so dependants can make a timestamp decision after the step.
                Outputs = step.Outputs.Select(path => new FileItem { Path = path }).ToList(),
                Environment = environment,
                CanExecuteRemotely = false,
                EstimatedDuration = TimeSpan.FromSeconds(1),
                ContinueOnError = step.ContinueOnError,
                ModuleName = $"Target:{phase}",
                SuccessfulExecutionCallback = _ =>
                {
                    if (step.Outputs.Count == 0)
                    {
                        _inputSnapshot.Clear();
                    }
                    else
                    {
                        _inputSnapshot.Invalidate(step.Outputs);
                    }

                    return Task.CompletedTask;
                }
            };

            graph.AddAction(action);
            actions.Add(action);
        }

        return actions;
    }

    private void BuildPostBuildStepActions(
        ActionGraph graph,
        string targetName,
        IReadOnlyList<BuildStep> steps)
    {
        if (steps.Count == 0)
        {
            return;
        }

        var dependencyActions = graph.Actions.ToList();
        var postBuildActions = BuildStepActions(graph, targetName, steps, "post");

        foreach (var postBuildAction in postBuildActions)
        {
            foreach (var dependencyAction in dependencyActions)
            {
                postBuildAction.Dependencies.Add(dependencyAction);
                dependencyAction.Dependents.Add(postBuildAction);
            }
        }

        for (var i = 1; i < postBuildActions.Count; ++i)
        {
            var previousAction = postBuildActions[i - 1];
            var currentAction = postBuildActions[i];
            currentAction.Dependencies.Add(previousAction);
            previousAction.Dependents.Add(currentAction);
        }
    }

    private (List<FileItem> ObjectFiles, List<BuildAction> Actions) BuildModuleActions(
        ActionGraph graph,
        ModuleRules module,
        TargetRules target,
        Dictionary<string, List<FileItem>> moduleOutputs)
    {
        var objectFiles = new List<FileItem>();
        var compileActions = new List<BuildAction>();
        var moduleActionCount = 0;
        string NextActionId() => $"{_actionIdPrefix}{module.Name}:action_{++moduleActionCount:D6}";
        ResolveModuleDirectory(graph, module, target);
        var sourceDir = module.SourceDirectory ?? $"Source/{module.Name}";
        var fullSourceDir = Path.Combine(_context.ProjectRoot, sourceDir);

        var sourceFiles = ModuleSourceFiles.Collect(module, target, _context, _inputSnapshot.EnumerateFiles).ToList();

        if (_unityBuildProvider != null && _context.UseUnityBuild && ModuleSourceFiles.UsesUnityBuild(module, target))
        {
            var originalSources = sourceFiles.ToHashSet(PathComparer);
            sourceFiles = _unityBuildProvider.PrepareSources(module, sourceFiles, _context,
                GetModuleIntermediateDirectory(module), target.UseAdaptiveUnityBuild, graph.AddDiagnostic).ToList();
            // Only the generated unity files can have changed.
            _inputSnapshot.Invalidate(sourceFiles.Where(path => !originalSources.Contains(path)));
        }

        // Build include paths (resolving dependencies)
        var includePaths = BuildIncludePaths(module);

        // Build definitions (including dependency definitions)
        var definitions = BuildDefinitions(module, target);
        var compileSettings = ModuleLanguageSettings.Resolve(module, target);

        // PCH action if needed
        BuildAction? pchAction = null;
        string? pchFile = null;
        var pchHeader = module.PrecompiledHeaderFile ?? module.SharedPCHHeaderFile;
        if (_context.UsePCH && target.UsePCHFiles && module.PCHUsage is not (PCHUsage.None or PCHUsage.NoPCHs) &&
            !string.IsNullOrEmpty(pchHeader) && sourceFiles.Any(path => Path.GetExtension(path) is not (".c" or ".m" or ".mm")))
        {
            pchHeader = ResolvePchHeader(pchHeader, fullSourceDir, includePaths);
            (pchAction, pchFile) = CreatePCHAction(graph, module, target, pchHeader, includePaths, definitions, NextActionId());
            // MSVC emits an object alongside the PCH containing header definitions
            // and debug types. It must participate in the final link/archive.
            objectFiles.AddRange(pchAction.Outputs.Where(output => output.Path.EndsWith(_toolchain.ObjectFileExtension, StringComparison.OrdinalIgnoreCase)));
            compileActions.Add(pchAction);
        }

        // Create compile actions for each source file
        foreach (var sourceFile in sourceFiles)
        {
            // C and Objective-C(++) translation units cannot consume a C++ precompiled header.
            var usesPch = pchFile != null && Path.GetExtension(sourceFile) is not (".c" or ".m" or ".mm");
            var relativePath = Path.GetRelativePath(_context.ProjectRoot, sourceFile);
            var objectFile = GetObjectFilePath(module, relativePath);

            var inputFiles = new List<FileItem>
            {
                CreateHashedInput(sourceFile)
            };

            // Add PCH as input if present
            if (usesPch)
            {
                inputFiles.Add(new FileItem { Path = pchFile! });
            }

            var outputFile = new FileItem { Path = objectFile };

            var compileRequest = new CompileRequest
            {
                SourceFile = sourceFile,
                OutputFile = objectFile,
                Configuration = _context.Configuration,
                IncludePaths = includePaths,
                Definitions = definitions,
                CppStandard = compileSettings.CppStandard,
                Optimization = GetOptimizationLevel(module, target),
                WarningLevel = compileSettings.WarningLevel,
                TreatWarningsAsErrors = compileSettings.TreatWarningsAsErrors,
                EnableRTTI = module.EnableRTTI,
                EnableExceptions = module.EnableExceptions,
                GenerateDebugInfo = target.GenerateDebugInfo,
                PrecompiledHeader = usesPch ? pchFile : null,
                PrecompiledHeaderInclude = usesPch ? pchHeader : null,
                AdditionalFlags = module.AdditionalCompilerFlags.ToList(),
                CodeGeneration = GetCodeGeneration(target)
            };

            var dependencyFile = GetDependencyFilePath(objectFile);
            var dependencyFormat = GetDependencyFormat();
            var commandLine = BuildCompileCommandLine(compileRequest, dependencyFile);
            var commandContentState = CreateCommandContentState(commandLine);
            inputFiles.Add(CreateCompileStateInput(
                sourceFile,
                objectFile,
                dependencyFile,
                dependencyFormat,
                commandContentState));
            if (commandLine.ResponseFile != null)
            {
                inputFiles.Add(new FileItem
                {
                    Path = commandLine.ResponseFile,
                    ForceOutOfDate = commandLine.ResponseFileChanged,
                    Digest = GetFileDigest(commandLine.ResponseFile)
                });
            }

            var action = new BuildAction
            {
                Id = NextActionId(),
                Type = ActionType.Compile,
                Description = $"Compile {Path.GetFileName(sourceFile)}",
                CommandLine = commandLine.CommandLine,
                WorkingDirectory = _context.ProjectRoot,
                Inputs = inputFiles,
                Outputs = [outputFile],
                SideOutputs = ActionSideOutputs.ForCompile(_commandBuilder, compileRequest),
                DependencyFile = dependencyFile,
                DependencyFormat = dependencyFormat,
                ModuleName = module.Name,
                CanExecuteRemotely = true,
                EstimatedDuration = TimeSpan.FromSeconds(3),
                Environment = new Dictionary<string, string>(_toolchain.Environment),
                SuccessfulExecutionCallback = CreateCompileSuccessCallback(
                    sourceFile,
                    objectFile,
                    dependencyFile,
                    dependencyFormat,
                    commandContentState)
            };

            // Add dependency on PCH action
            if (usesPch)
            {
                action.Dependencies.Add(pchAction!);
                pchAction!.Dependents.Add(action);
            }

            graph.AddAction(action);
            compileActions.Add(action);
            objectFiles.Add(outputFile);
        }

        BuildAssemblyActions(graph, module, target, fullSourceDir, includePaths, definitions, objectFiles, compileActions);
        AddResourceActions(graph, module, target, fullSourceDir, includePaths, objectFiles, compileActions);
        return (objectFiles, compileActions);
    }

    private FileItem CreateCompileStateInput(
        string sourceFile,
        string outputFile,
        string dependencyFile,
        CompilerDependencyFormat dependencyFormat,
        string commandContentState)
    {
        var statePath = $"{outputFile}.inputs.state";
        if (GenerationOnly || !CompilerDependencyFile.TryRead(
                dependencyFile,
                dependencyFormat,
                _context.ProjectRoot,
                out var dependencies,
                _inputSnapshot.FileExists))
        {
            return new FileItem
            {
                Path = statePath,
                ForceOutOfDate = true,
                IgnoreTimestamp = true
            };
        }

        _reportedDependencies[outputFile] = dependencies;
        var state = CreateCompileContentState(sourceFile, dependencies, commandContentState);
        return WriteContentState(statePath, state);
    }

    private string CreateCompileContentState(
        string sourceFile,
        IReadOnlyList<string> dependencies,
        string commandContentState)
    {
        var inputs = dependencies
            .Append(sourceFile)
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .OrderBy(path => path, PathComparer)
            .ToList();
        // A source can leave a unity batch (or be deleted) since the previous
        // compiler dependency scan. Fingerprint its absence so this is a rebuild,
        // not a graph-construction failure while hashing the old dependency list.
        var digests = _inputSnapshot.GetDigests(inputs.Where(_inputSnapshot.FileExists));
        var inputContent = string.Join(
            "\n",
            inputs.Select(path => $"{path}|{(digests.TryGetValue(path, out var digest) ? digest.ToString() : "missing")}"));
        return _digestCalculator.ComputeDigest(
            $"inputs-v3\n{inputContent}\ncommand|{commandContentState}").ToString();
    }

    private Func<CancellationToken, Task> CreateCompileSuccessCallback(
        string sourceFile,
        string outputFile,
        string dependencyFile,
        CompilerDependencyFormat dependencyFormat,
        string commandContentState)
    {
        return _ =>
        {
            _inputSnapshot.Invalidate([outputFile, dependencyFile]);
            if (CompilerDependencyFile.TryRead(
                    dependencyFile,
                    dependencyFormat,
                    _context.ProjectRoot,
                    out var dependencies,
                    _inputSnapshot.FileExists))
            {
                var state = CreateCompileContentState(sourceFile, dependencies, commandContentState);
                WriteStateAtomically($"{outputFile}.inputs.state", state);
            }

            return Task.CompletedTask;
        };
    }

    private string CreateCommandContentState(CommandLineInfo commandLine)
    {
        if (GenerationOnly)
        {
            return string.Empty;
        }

        if (commandLine.ResponseFileChanged && commandLine.ResponseFile != null)
        {
            _inputSnapshot.Invalidate([commandLine.ResponseFile]);
        }

        var toolState = File.Exists(commandLine.ToolPath)
            ? GetFileDigest(commandLine.ToolPath).ToString()
            : "missing";
        var responseFileState = commandLine.ResponseFile == null
            ? string.Empty
            : GetFileDigest(commandLine.ResponseFile).ToString();
        var environmentState = string.Join(
            "\n",
            _toolchain.Environment.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"));
        return _digestCalculator.ComputeDigest(
            $"command-v1\n{commandLine.CommandLine}\n{commandLine.ToolPath}|{toolState}\n" +
            $"{responseFileState}\n{environmentState}").ToString();
    }

    private FileItem WriteContentState(string statePath, string state)
    {
        var stateChanged = !File.Exists(statePath) ||
            !string.Equals(File.ReadAllText(statePath), state, StringComparison.Ordinal);

        return new FileItem
        {
            Path = statePath,
            ForceOutOfDate = stateChanged,
            IgnoreTimestamp = true,
            PendingContentState = stateChanged ? state : null
        };
    }

    private ContentDigest GetFileDigest(string path)
    {
        return _inputSnapshot.GetDigest(path);
    }

    /// <summary>
    /// An input whose digest comes from the build's snapshot, so computing the action digest does not hash the
    /// file a second time. A file that does not exist yet (a generated source) is hashed when it is needed.
    /// </summary>
    private FileItem CreateHashedInput(string path)
    {
        return new FileItem
        {
            Path = path,
            Digest = !GenerationOnly && _inputSnapshot.FileExists(Path.GetFullPath(path)) ? GetFileDigest(path) : null
        };
    }

    private static void WriteStateAtomically(string statePath, string state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        var temporaryPath = $"{statePath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporaryPath, state);
        File.Move(temporaryPath, statePath, overwrite: true);
    }

    /// <summary>
    /// Resolves a PCH header name to a file. Compilers other than MSVC cannot search include paths for the
    /// header being precompiled, so the name is looked up in the module source directory, then the include paths.
    /// </summary>
    private static string ResolvePchHeader(string header, string sourceDirectory, IReadOnlyList<string> includePaths)
    {
        var candidate = Path.GetFullPath(Path.Combine(sourceDirectory, header));
        if (File.Exists(candidate) || Path.IsPathRooted(header))
        {
            return candidate;
        }

        foreach (var includePath in includePaths)
        {
            var inIncludePath = Path.GetFullPath(Path.Combine(includePath, header));
            if (File.Exists(inIncludePath))
            {
                return inIncludePath;
            }
        }

        return candidate;
    }

    private (BuildAction Action, string PchFile) CreatePCHAction(
        ActionGraph graph,
        ModuleRules module,
        TargetRules target,
        string pchHeader,
        IReadOnlyList<string> includePaths,
        IReadOnlyList<string> definitions,
        string actionId)
    {
        var pchOutput = Path.Combine(GetModuleIntermediateDirectory(module), "PCH",
            _commandBuilder.GetPrecompiledHeaderFileName(pchHeader));
        var pchSource = pchHeader;
        var compileSettings = ModuleLanguageSettings.Resolve(module, target);
        var outputs = new List<FileItem> { new() { Path = pchOutput } };
        if (_commandBuilder is MsvcCommandBuilder)
        {
            // Compile a dedicated translation unit; compiling the .h directly
            // does not establish MSVC's /Yc include boundary. The command builder
            // force-includes the same header used by every /Yu consumer.
            pchSource = Path.ChangeExtension(pchOutput, ".cpp");
            if (!GenerationOnly)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(pchSource)!);
                if (WriteResponseFileIfChanged(pchSource, ["// Generated PCH translation unit. The header is force-included."]))
                    _inputSnapshot.Invalidate([pchSource]);
            }
            outputs.Add(new FileItem { Path = Path.ChangeExtension(pchOutput, ".obj") });
        }

        var compileRequest = new CompileRequest
        {
            SourceFile = pchSource,
            OutputFile = pchOutput,
            Configuration = _context.Configuration,
            IncludePaths = includePaths,
            Definitions = definitions,
            CppStandard = compileSettings.CppStandard,
            Optimization = GetOptimizationLevel(module, target),
            WarningLevel = compileSettings.WarningLevel,
            TreatWarningsAsErrors = compileSettings.TreatWarningsAsErrors,
            EnableRTTI = module.EnableRTTI,
            EnableExceptions = module.EnableExceptions,
            GenerateDebugInfo = target.GenerateDebugInfo,
            CreatePrecompiledHeader = true,
            PrecompiledHeaderInclude = pchHeader,
            AdditionalFlags = module.AdditionalCompilerFlags.ToList(),
            CodeGeneration = GetCodeGeneration(target)
        };

        var dependencyFile = GetDependencyFilePath(pchOutput);
        var dependencyFormat = GetDependencyFormat();
        var commandLine = BuildCompileCommandLine(compileRequest, dependencyFile);
        var commandContentState = CreateCommandContentState(commandLine);
        var inputs = new List<FileItem>
        {
            new() { Path = pchHeader },
            CreateCompileStateInput(
                pchSource,
                pchOutput,
                dependencyFile,
                dependencyFormat,
                commandContentState)
        };
        if (!PathComparer.Equals(pchSource, pchHeader))
            inputs.Add(new FileItem { Path = pchSource });
        if (commandLine.ResponseFile != null)
        {
            inputs.Add(new FileItem
            {
                Path = commandLine.ResponseFile,
                ForceOutOfDate = commandLine.ResponseFileChanged
            });
        }

        var action = new BuildAction
        {
            Id = actionId,
            Type = ActionType.GeneratePCH,
            Description = $"Generate PCH {Path.GetFileName(pchHeader)}",
            CommandLine = commandLine.CommandLine,
            WorkingDirectory = _context.ProjectRoot,
            Inputs = inputs,
            Outputs = outputs,
            SideOutputs = ActionSideOutputs.ForCompile(_commandBuilder, compileRequest),
            DependencyFile = dependencyFile,
            DependencyFormat = dependencyFormat,
            ModuleName = module.Name,
            CanExecuteRemotely = false, // PCH generation is usually local
            EstimatedDuration = TimeSpan.FromSeconds(10),
            Environment = new Dictionary<string, string>(_toolchain.Environment),
            SuccessfulExecutionCallback = CreateCompileSuccessCallback(
                pchSource,
                pchOutput,
                dependencyFile,
                dependencyFormat,
                commandContentState)
        };

        graph.AddAction(action);
        return (action, pchOutput);
    }

    private void BuildLinkAction(
        ActionGraph graph,
        TargetRules target,
        IReadOnlyList<ModuleRules> modules,
        IReadOnlyList<string> importLibraries,
        Dictionary<string, List<FileItem>> moduleOutputs,
        Dictionary<string, List<BuildAction>> moduleCompileActions)
    {
        var allObjectFiles = moduleOutputs.Values.SelectMany(o => o).ToList();
        if (allObjectFiles.Count == 0) return;

        var outputName = target.OutputName ?? target.Name;
        var outputExtension = target.Type switch
        {
            TargetType.Executable => _toolchain.ExecutableExtension,
            TargetType.SharedLibrary => _toolchain.SharedLibraryExtension,
            TargetType.StaticLibrary => _toolchain.StaticLibraryExtension,
            _ => ""
        };

        var outputPath = Path.Combine(
            target.OutputDirectory ?? _context.OutputDirectory,
            outputName + outputExtension);

        // Collect libraries from the compiled modules. Modules provided by dependent
        // library targets are linked through their import libraries instead.
        var libraries = modules.SelectMany(m => m.PublicLibraries.Concat(m.PrivateLibraries))
            .Concat(importLibraries)
            .Distinct()
            .ToList();
        // Public system libraries are a usage requirement: imported modules' inline code (headers) calls them too.
        var systemLibraries = modules.Concat(_moduleDict.Values)
            .SelectMany(m => m.PublicSystemLibraries)
            .Distinct()
            .ToList();
        var frameworks = modules.SelectMany(m => m.PublicFrameworks).Distinct().ToList();
        var linkerFlags = modules.SelectMany(m => m.AdditionalLinkerFlags).Distinct().ToList();

        var linkRequest = new LinkRequest
        {
            ObjectFiles = allObjectFiles.Select(o => o.Path).ToList(),
            OutputFile = outputPath,
            OutputType = target.Type,
            Configuration = _context.Configuration,
            Libraries = libraries,
            SystemLibraries = systemLibraries,
            Frameworks = frameworks,
            GenerateDebugInfo = target.GenerateDebugInfo,
            IncrementalLinking = target.UseIncrementalLinking,
            WriteSoname = target.WriteSoname,
            AdditionalFlags = linkerFlags,
            CodeGeneration = GetCodeGeneration(target),
            WebAssembly = GetWebAssemblyLinkInputs(modules)
        };

        var isArchive = target.Type == TargetType.StaticLibrary;
        var commandLine = isArchive
            ? BuildArchiveCommandLine(new ArchiveRequest
            {
                ObjectFiles = linkRequest.ObjectFiles,
                OutputFile = outputPath,
                CodeGeneration = linkRequest.CodeGeneration
            })
            : BuildLinkCommandLine(linkRequest);
        var inputFiles = new List<FileItem>(allObjectFiles);
        var libraryInputPaths = libraries
            .Select(ResolveLibraryInputPath)
            .Where(path => path != null)
            .Select(path => path!)
            .Distinct(PathComparer)
            .OrderBy(path => path, PathComparer)
            .ToList();
        inputFiles.AddRange(libraryInputPaths.Select(path => new FileItem { Path = path }));
        // Files the toolchain reads besides objects and libraries (JavaScript libraries, packed content) relink too.
        var extraInputPaths = isArchive ? new List<string>() : ExpandLinkInputFiles(_commandBuilder.GetLinkInputFiles(linkRequest));
        inputFiles.AddRange(extraInputPaths.Select(path => new FileItem { Path = path }));
        var libraryState = string.Join(
            "\n",
            libraryInputPaths.Concat(extraInputPaths).Select(path => $"{path}|{GetFileDigest(path)}"));
        var linkStatePath = Path.Combine(
            _intermediateDirectory,
            "Link",
            $"{outputName}.inputs.state");
        inputFiles.Add(WriteContentState(
            linkStatePath,
            _digestCalculator.ComputeDigest(
                $"link-v1\ncommand|{CreateCommandContentState(commandLine)}\n{libraryState}").ToString()));

        if (commandLine.ResponseFile != null)
        {
            inputFiles.Add(new FileItem
            {
                Path = commandLine.ResponseFile,
                ForceOutOfDate = commandLine.ResponseFileChanged
            });
        }

        var linkAction = new BuildAction
        {
            Id = GenerateActionId(),
            Type = isArchive ? ActionType.Archive : ActionType.Link,
            Description = isArchive ? $"Archive {outputName}" : $"Link {outputName}",
            CommandLine = commandLine.CommandLine,
            WorkingDirectory = _context.ProjectRoot,
            Inputs = inputFiles,
            Outputs = [new FileItem { Path = outputPath, IsExecutable = target.Type == TargetType.Executable }],
            SideOutputs = isArchive ? [] : ActionSideOutputs.ForLink(_commandBuilder, linkRequest),
            CanExecuteRemotely = false, // Linking is usually local
            EstimatedDuration = TimeSpan.FromSeconds(10),
            Environment = new Dictionary<string, string>(_toolchain.Environment),
            SuccessfulExecutionCallback = _ =>
            {
                _inputSnapshot.Invalidate([outputPath]);
                return Task.CompletedTask;
            }
        };

        // Add dependencies on all compile actions
        foreach (var compileActions in moduleCompileActions.Values)
        {
            foreach (var compileAction in compileActions)
            {
                linkAction.Dependencies.Add(compileAction);
                compileAction.Dependents.Add(linkAction);
            }
        }

        graph.AddAction(linkAction);
        if (!isArchive) AddPostLinkActions(graph, target, linkRequest, linkAction);
    }

    /// <summary>
    /// The WebAssembly link contributions of the linked modules, with paths resolved against each module's source
    /// directory.
    /// </summary>
    private WebAssemblyLinkInputs GetWebAssemblyLinkInputs(IReadOnlyList<ModuleRules> modules)
    {
        if (modules.All(module => module.WebAssemblySettings.IsEmpty))
            return WebAssemblyLinkInputs.Empty;

        IReadOnlyList<string> Resolve(Func<ModuleWebAssemblySettings, List<string>> select) => modules
            .SelectMany(module => select(module.WebAssemblySettings).Select(path => Path.GetFullPath(path,
                Path.GetFullPath(module.SourceDirectory ?? $"Source/{module.Name}", _context.ProjectRoot))))
            .Distinct(PathComparer)
            .ToList();

        return new WebAssemblyLinkInputs
        {
            JsLibraries = Resolve(settings => settings.JsLibraries),
            PreJs = Resolve(settings => settings.PreJs),
            PostJs = Resolve(settings => settings.PostJs),
            ExportedFunctions = modules.SelectMany(module => module.WebAssemblySettings.ExportedFunctions)
                .Distinct(StringComparer.Ordinal)
                .ToList()
        };
    }

    /// <summary>
    /// Existing files among <paramref name="paths"/>, with folders replaced by the files under them, sorted.
    /// </summary>
    private List<string> ExpandLinkInputFiles(IReadOnlyList<string> paths) => paths
        .SelectMany(path => Directory.Exists(path)
            ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
            : File.Exists(path) ? [path] : [])
        .Select(Path.GetFullPath)
        .Distinct(PathComparer)
        .OrderBy(path => path, PathComparer)
        .ToList();

    private string? ResolveLibraryInputPath(string library)
    {
        var candidate = Path.IsPathRooted(library)
            ? library
            : Path.Combine(_context.ProjectRoot, library);
        if (File.Exists(candidate))
        {
            return Path.GetFullPath(candidate);
        }

        if (Path.GetExtension(candidate).Length == 0)
        {
            var candidateWithExtension = candidate + _toolchain.StaticLibraryExtension;
            if (File.Exists(candidateWithExtension))
            {
                return Path.GetFullPath(candidateWithExtension);
            }
        }

        return null;
    }

    private IReadOnlyList<string> BuildIncludePaths(ModuleRules module) =>
        new ModuleCompileEnvironment(_context.ProjectRoot, _moduleDict).GetIncludePaths(module);

    private IReadOnlyList<string> BuildDefinitions(ModuleRules module, TargetRules target) =>
        new ModuleCompileEnvironment(_context.ProjectRoot, _moduleDict).GetDefinitions(module, target, _context);

    private OptimizationLevel GetOptimizationLevel(ModuleRules module, TargetRules target)
    {
        if (module.OptimizeCode.HasValue)
            return module.OptimizeCode.Value;

        // Development is optimised like Release: it keeps its asserts, profiling and tools through its definitions, not
        // through the optimiser. Debug is the configuration without optimisation; a module that has to be stepped
        // through in Development sets OptimizeCode.
        return _context.Configuration switch
        {
            BuildConfiguration.Debug => OptimizationLevel.Disabled,
            BuildConfiguration.Development => OptimizationLevel.Shipping,
            BuildConfiguration.Release => OptimizationLevel.Shipping,
            BuildConfiguration.Shipping => OptimizationLevel.Shipping,
            _ => OptimizationLevel.Debug
        };
    }

    private string GetObjectFilePath(ModuleRules module, string sourceRelativePath)
    {
        var generatedRoot = Path.GetFullPath(Path.Combine(GetModuleIntermediateDirectory(module), "Unity"));
        var fullSource = Path.GetFullPath(sourceRelativePath, _context.ProjectRoot);
        if (PathComparer.Equals(Path.GetDirectoryName(fullSource), generatedRoot))
            return fullSource + _toolchain.ObjectFileExtension;
        var sourcePathWithinModule = GetSourcePathWithinModule(module, sourceRelativePath);
        var sourceDirectory = Path.GetDirectoryName(sourcePathWithinModule);
        var objectName = Path.GetFileName(sourcePathWithinModule) + _toolchain.ObjectFileExtension;

        return string.IsNullOrEmpty(sourceDirectory)
            ? Path.Combine(GetModuleIntermediateDirectory(module), objectName)
            : Path.Combine(GetModuleIntermediateDirectory(module), sourceDirectory, objectName);
    }

    private static string GetSourcePathWithinModule(ModuleRules module, string sourceRelativePath)
    {
        var normalizedSourcePath = NormalizeRelativePath(sourceRelativePath);
        var moduleSourceDirectory = NormalizeRelativePath(module.SourceDirectory ?? $"Source/{module.Name}");

        if (normalizedSourcePath.StartsWith(moduleSourceDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return normalizedSourcePath[(moduleSourceDirectory.Length + 1)..];
        }

        return ContainSourcePath(normalizedSourcePath);
    }

    private static string NormalizeRelativePath(string path)
    {
        return path
            .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);
    }

    private CommandLineInfo BuildCompileCommandLine(CompileRequest request, string dependencyFile)
    {
        return BuildToolCommandLine(
            _toolchain.CompilerPath,
            _commandBuilder.BuildCompileArguments(request, dependencyFile),
            Path.GetDirectoryName(request.OutputFile)!,
            $"{Path.GetFileNameWithoutExtension(request.OutputFile)}.compile.rsp");
    }

    private string GetDependencyFilePath(string outputFile) => _commandBuilder.GetDependencyFilePath(outputFile);

    private CompilerDependencyFormat GetDependencyFormat() => _commandBuilder.DependencyFormat;

    private CommandLineInfo BuildLinkCommandLine(LinkRequest request)
    {
        return BuildToolCommandLine(
            _toolchain.LinkerPath,
            _commandBuilder.BuildLinkArguments(request),
            Path.GetDirectoryName(request.OutputFile)!,
            $"{Path.GetFileNameWithoutExtension(request.OutputFile)}.link.rsp");
    }

    private CommandLineInfo BuildArchiveCommandLine(ArchiveRequest request)
    {
        return BuildToolCommandLine(
            _toolchain.ArchiverPath,
            _commandBuilder.BuildArchiveArguments(request),
            Path.GetDirectoryName(request.OutputFile)!,
            $"{Path.GetFileNameWithoutExtension(request.OutputFile)}.archive.rsp");
    }

    private CommandLineInfo BuildToolCommandLine(
        string toolPath,
        IReadOnlyList<string> args,
        string responseFileDirectory,
        string responseFileName)
    {
        if (GenerationOnly)
        {
            // A real build reads the response files at these paths; generators only read the arguments.
            var arguments = string.Join(' ', ResponseFileFormatter.Format(args, _commandBuilder.ResponseFileQuoting));
            return new CommandLineInfo($"\"{toolPath}\" {arguments}", toolPath, null, false);
        }

        Directory.CreateDirectory(responseFileDirectory);

        var responseFile = Path.Combine(responseFileDirectory, responseFileName);
        var responseFileChanged = WriteResponseFileIfChanged(
            responseFile,
            ResponseFileFormatter.Format(args, _commandBuilder.ResponseFileQuoting));

        return new CommandLineInfo(
            $"\"{toolPath}\" @\"{responseFile}\"",
            toolPath,
            responseFile,
            responseFileChanged);
    }

    internal static bool WriteResponseFileIfChanged(string responseFile, IReadOnlyList<string> args)
    {
        var content = args.Count == 0
            ? string.Empty
            : string.Join(System.Environment.NewLine, args) + System.Environment.NewLine;

        if (File.Exists(responseFile) && File.ReadAllText(responseFile) == content)
        {
            return false;
        }

        File.WriteAllText(responseFile, content);
        return true;
    }

    private sealed record CommandLineInfo(
        string CommandLine,
        string ToolPath,
        string? ResponseFile,
        bool ResponseFileChanged);

    private string GenerateActionId() => $"{_actionIdPrefix}action_{Interlocked.Increment(ref _actionCounter):D6}";

    private IReadOnlyList<ModuleRules> TopologicalSortModules(IReadOnlyList<ModuleRules> modules)
    {
        var moduleDict = modules.ToDictionary(m => m.Name);
        var result = new List<ModuleRules>();
        var visited = new HashSet<string>();
        var visiting = new HashSet<string>();

        void Visit(ModuleRules module)
        {
            if (visited.Contains(module.Name))
                return;
            if (visiting.Contains(module.Name))
                throw new InvalidOperationException($"Circular dependency detected: {module.Name}");

            visiting.Add(module.Name);

            foreach (var depName in module.PublicDependencies.Concat(module.PrivateDependencies))
            {
                if (moduleDict.TryGetValue(depName, out var dep))
                {
                    Visit(dep);
                }
            }

            visiting.Remove(module.Name);
            visited.Add(module.Name);
            result.Add(module);
        }

        foreach (var module in modules)
        {
            Visit(module);
        }

        return result;
    }
}
