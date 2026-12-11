// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Toolchain-specific parts of the action graph: code generation settings and the extra actions some toolchains need.
/// </summary>
public sealed partial class ActionGraphBuilder
{
    private (TargetRules Target, CodeGenerationSettings Settings)? _codeGeneration;

    /// <summary>
    /// The code generation settings of <paramref name="target"/>, computed and checked once per target.
    /// </summary>
    /// <exception cref="InvalidOperationException">The settings cannot be combined, or the toolchain cannot build them.</exception>
    private CodeGenerationSettings GetCodeGeneration(TargetRules target)
    {
        if (_codeGeneration is { } cached && ReferenceEquals(cached.Target, target))
        {
            return cached.Settings;
        }

        var settings = target.GetCodeGenerationSettings();
        var errors = settings.Validate().Concat(_commandBuilder.GetUnsupportedSettings(settings)).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Target '{target.Name}' cannot be built: {string.Join(" ", errors)}");
        }

        _codeGeneration = (target, settings);
        return settings;
    }

    /// <summary>
    /// Adds the actions that follow a link: the toolchain's post-link commands (such as dsymutil) and, for a macOS
    /// executable that asks for one, its application bundle.
    /// </summary>
    private void AddPostLinkActions(ActionGraph graph, TargetRules target, LinkRequest request, BuildAction linkAction)
    {
        var outputName = Path.GetFileName(request.OutputFile);
        var commands = _commandBuilder.GetPostLinkCommands(request);
        for (var index = 0; index < commands.Count; index++)
        {
            var command = commands[index];
            var commandLine = $"\"{command.ToolPath}\" {string.Join(" ", command.Arguments)}";
            var state = WriteContentState(
                Path.Combine(_intermediateDirectory, "Link", $"{outputName}.post-link-{index}.state"),
                _digestCalculator.ComputeDigest($"post-link-v1\n{commandLine}").ToString());

            AddDependentAction(graph, linkAction, new BuildAction
            {
                Id = GenerateActionId(),
                Type = ActionType.Custom,
                Description = command.Description,
                CommandLine = commandLine,
                WorkingDirectory = _context.ProjectRoot,
                Inputs = [new FileItem { Path = request.OutputFile }, state],
                Outputs = command.Outputs.Select(path => new FileItem { Path = path }).ToList(),
                CanExecuteRemotely = false,
                EstimatedDuration = TimeSpan.FromSeconds(5),
                Environment = new Dictionary<string, string>(_toolchain.Environment)
            });
        }

        if (_context.Platform == TargetPlatform.Mac && request.CodeGeneration.AppBundle && request.OutputType == TargetType.Executable)
        {
            AddDependentAction(graph, linkAction, CreateAppBundleAction(target, request));
        }
    }

    private BuildAction CreateAppBundleAction(TargetRules target, LinkRequest request)
    {
        var linkedLibraries = request.Libraries.Where(library =>
            library.EndsWith(_toolchain.SharedLibraryExtension, StringComparison.OrdinalIgnoreCase) &&
            (Path.IsPathRooted(library) || library.Contains('/') || library.Contains('\\')));
        var bundle = MacAppBundle.Create(request.OutputFile, target.MacSettings, linkedLibraries, _context.ProjectRoot);
        var bundleState = string.Join("\n", bundle.Files.Select(file => $"{file.Source}|{file.Destination}"));
        var state = WriteContentState(
            Path.Combine(_intermediateDirectory, "Link", $"{Path.GetFileName(request.OutputFile)}.bundle.state"),
            _digestCalculator.ComputeDigest($"app-bundle-v1\n{bundle.InfoPlist}\n{bundleState}").ToString());

        return new BuildAction
        {
            Id = GenerateActionId(),
            Type = ActionType.Copy,
            Description = $"Bundle {Path.GetFileName(bundle.BundlePath)}",
            CommandLine = $"managed: bundle {bundle.BundlePath}",
            ManagedAction = (_, _) => Task.FromResult(bundle.Write()),
            WorkingDirectory = _context.ProjectRoot,
            Inputs = bundle.Files.Select(file => new FileItem { Path = file.Source }).Append(state).ToList(),
            Outputs = bundle.Outputs.Select(path => new FileItem { Path = path }).ToList(),
            CanExecuteRemotely = false,
            EstimatedDuration = TimeSpan.FromSeconds(1),
            SuccessfulExecutionCallback = _ =>
            {
                _inputSnapshot.Invalidate(bundle.Outputs);
                return Task.CompletedTask;
            }
        };
    }

    /// <summary>
    /// Adds an action that compiles each of the module's Windows resource scripts (<c>.rc</c>) into a <c>.res</c>
    /// file linked with its objects. Static libraries cannot carry resources, so their scripts are left out.
    /// </summary>
    private void AddResourceActions(
        ActionGraph graph,
        ModuleRules module,
        TargetRules target,
        string sourceDirectory,
        IReadOnlyList<string> includePaths,
        List<FileItem> objectFiles,
        List<BuildAction> actions)
    {
        var compiler = _toolchain.ResourceCompilerPath;
        if (compiler == null || target.Type == TargetType.StaticLibrary) return;

        var resourceFiles = _inputSnapshot.EnumerateFiles(sourceDirectory)
            .Where(path => Path.GetExtension(path).Equals(".rc", StringComparison.OrdinalIgnoreCase))
            .Where(path => PlatformFolders.IsIncludedForPlatform(Path.GetRelativePath(sourceDirectory, path), _context.Platform))
            .OrderBy(path => path, PathComparer)
            .ToList();
        if (resourceFiles.Count == 0) return;

        var definitions = WindowsResourceCompiler.GetConfigurationDefinitions(_context.Configuration)
            .Concat(target.GlobalDefinitions)
            .Concat(module.PublicDefinitions)
            .Concat(module.PrivateDefinitions)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var includePath = WindowsResourceCompiler.GetIncludePath(includePaths, _toolchain.Environment.GetValueOrDefault("INCLUDE"));

        foreach (var resourceFile in resourceFiles)
        {
            var output = Path.ChangeExtension(GetObjectFilePath(module, Path.GetRelativePath(_context.ProjectRoot, resourceFile)), ".res");
            var commandLine = $"\"{compiler}\" {string.Join(" ", WindowsResourceCompiler.GetArguments(resourceFile, output, definitions))}";
            var state = WriteContentState(
                output + ".state",
                _digestCalculator.ComputeDigest($"resource-v1\n{commandLine}\n{includePath}").ToString());

            var action = new BuildAction
            {
                Id = GenerateActionId(),
                Type = ActionType.Custom,
                Description = $"Compile {Path.GetFileName(resourceFile)}",
                CommandLine = commandLine,
                WorkingDirectory = Path.GetDirectoryName(resourceFile)!,
                Inputs = [new FileItem { Path = resourceFile }, state],
                Outputs = [new FileItem { Path = output }],
                ModuleName = module.Name,
                CanExecuteRemotely = false,
                EstimatedDuration = TimeSpan.FromSeconds(1),
                Environment = new Dictionary<string, string>(_toolchain.Environment) { ["INCLUDE"] = includePath }
            };

            graph.AddAction(action);
            actions.Add(action);
            objectFiles.Add(action.Outputs[0]);
        }
    }

    private static void AddDependentAction(ActionGraph graph, BuildAction dependency, BuildAction action)
    {
        action.Dependencies.Add(dependency);
        dependency.Dependents.Add(action);
        graph.AddAction(action);
    }
}
