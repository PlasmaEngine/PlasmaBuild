// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Graph;

public sealed partial class ActionGraphBuilder
{
    /// <summary>
    /// Adds an assemble action for each of the module's assembly sources the toolchain's assembler takes. The objects
    /// are linked with the module's other objects.
    /// </summary>
    private void BuildAssemblyActions(
        ActionGraph graph,
        ModuleRules module,
        TargetRules target,
        string fullSourceDir,
        IReadOnlyList<string> includePaths,
        IReadOnlyList<string> definitions,
        List<FileItem> objectFiles,
        List<BuildAction> compileActions)
    {
        if (!module.HasAssemblySources)
        {
            return;
        }

        var assembler = _toolchain.Assembler ?? throw new InvalidOperationException(
            $"Module '{module.Name}' has assembly sources, but the {_toolchain.Name} toolchain for {_context.Platform} " +
            "has no assembler.");
        var sources = CollectAssemblySources(module, target, assembler, fullSourceDir);
        if (sources.Count == 0)
        {
            return;
        }

        if (Path.IsPathRooted(assembler.ToolPath) && !File.Exists(assembler.ToolPath))
        {
            throw new InvalidOperationException(
                $"Module '{module.Name}' has assembly sources, but the assembler was not found at '{assembler.ToolPath}'.");
        }

        foreach (var sourceFile in sources)
        {
            var objectFile = GetObjectFilePath(module, Path.GetRelativePath(_context.ProjectRoot, sourceFile));
            var request = new AssembleRequest
            {
                SourceFile = sourceFile,
                OutputFile = objectFile,
                Configuration = _context.Configuration,
                IncludePaths = includePaths,
                Definitions = definitions,
                GenerateDebugInfo = target.GenerateDebugInfo,
                AdditionalFlags = module.AdditionalAssemblerFlags.ToList()
            };

            var dependencyFormat = assembler.GetDependencyFormat(sourceFile);
            var dependencyFile = dependencyFormat == null ? null : assembler.GetDependencyFilePath(objectFile);
            var commandLine = BuildAssembleCommandLine(assembler, request, dependencyFile);
            var commandContentState = CreateCommandContentState(commandLine);

            // Without a dependency file, the source and the command alone decide whether to assemble again.
            var inputFiles = new List<FileItem>
            {
                new() { Path = sourceFile },
                dependencyFormat is { } format
                    ? CreateCompileStateInput(sourceFile, objectFile, dependencyFile!, format, commandContentState)
                    : WriteContentState($"{objectFile}.inputs.state", CreateCompileContentState(sourceFile, [], commandContentState))
            };
            if (commandLine.ResponseFile != null)
            {
                inputFiles.Add(new FileItem
                {
                    Path = commandLine.ResponseFile,
                    ForceOutOfDate = commandLine.ResponseFileChanged
                });
            }

            var outputFile = new FileItem { Path = objectFile };
            var action = new BuildAction
            {
                Id = GenerateActionId(),
                Type = ActionType.Compile,
                Description = $"Assemble {Path.GetFileName(sourceFile)}",
                CommandLine = commandLine.CommandLine,
                WorkingDirectory = _context.ProjectRoot,
                Inputs = inputFiles,
                Outputs = [outputFile],
                ModuleName = module.Name,
                // Included files are not tracked for every assembler, so a worker could miss them.
                CanExecuteRemotely = false,
                EstimatedDuration = TimeSpan.FromSeconds(1),
                Environment = new Dictionary<string, string>(_toolchain.Environment),
                SuccessfulExecutionCallback = dependencyFormat is { } successFormat
                    ? CreateCompileSuccessCallback(sourceFile, objectFile, dependencyFile!, successFormat, commandContentState)
                    : null
            };

            graph.AddAction(action);
            compileActions.Add(action);
            objectFiles.Add(outputFile);
        }
    }

    private List<string> CollectAssemblySources(ModuleRules module, TargetRules target, IAssembler assembler, string fullSourceDir)
    {
        var generatedFiles = target.PreBuildSteps.SelectMany(step => step.Outputs)
            .Select(path => Path.GetFullPath(path, _context.ProjectRoot))
            .ToHashSet(PathComparer);
        var listedSources = module.AssemblySources.Select(path => Path.GetFullPath(path, fullSourceDir)).ToList();
        foreach (var source in listedSources.Where(source => !File.Exists(source) && !generatedFiles.Contains(source)))
        {
            throw new InvalidOperationException(
                $"Module '{module.Name}' lists the assembly source '{source}', which does not exist.");
        }

        var collectedSources = module.CollectAssemblySources
            ? _inputSnapshot.EnumerateFiles(fullSourceDir)
                .Concat(generatedFiles.Where(path => ModuleSourceFiles.IsWithinDirectory(fullSourceDir, path)))
            : [];
        return listedSources.Concat(collectedSources)
            .Where(assembler.CanAssemble)
            .Where(path => PlatformFolders.IsIncludedForPlatform(Path.GetRelativePath(fullSourceDir, path), _context.Platform))
            .Distinct(PathComparer)
            .OrderBy(path => path, PathComparer)
            .ToList();
    }

    private CommandLineInfo BuildAssembleCommandLine(IAssembler assembler, AssembleRequest request, string? dependencyFile)
    {
        var args = assembler.BuildAssembleArguments(request, dependencyFile);
        var outputDirectory = Path.GetDirectoryName(request.OutputFile)!;
        Directory.CreateDirectory(outputDirectory);
        if (assembler.ResponseFileQuoting is not { } quoting)
        {
            return new CommandLineInfo($"\"{assembler.ToolPath}\" {string.Join(" ", args)}", assembler.ToolPath, null, false);
        }

        var responseFile = Path.Combine(outputDirectory, $"{Path.GetFileNameWithoutExtension(request.OutputFile)}.assemble.rsp");
        var responseFileChanged = WriteResponseFileIfChanged(responseFile, ResponseFileFormatter.Format(args, quoting));
        return new CommandLineInfo($"\"{assembler.ToolPath}\" @\"{responseFile}\"", assembler.ToolPath, responseFile, responseFileChanged);
    }
}
