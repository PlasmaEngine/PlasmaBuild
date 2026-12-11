// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Graph;

public sealed partial class ActionGraphBuilder
{
    /// <summary>
    /// Packagers whose steps package the target after it is linked. Packagers for other platforms than the build
    /// context's are ignored.
    /// </summary>
    public IReadOnlyList<IPlatformPackager> Packagers { get; init; } = [];

    /// <summary>
    /// Adds the packaging steps of <see cref="Packagers"/>, in order, after every other action of the target.
    /// </summary>
    private void BuildPackageActions(
        ActionGraph graph,
        TargetRules target,
        IReadOnlyList<ModuleRules> modules,
        IReadOnlyList<string> importLibraries)
    {
        var packagers = Packagers.Where(packager => packager.Platform == _context.Platform).ToList();
        if (packagers.Count == 0)
        {
            return;
        }

        var request = new PackageRequest
        {
            Target = target,
            Context = _context,
            Toolchain = _toolchain,
            PrimaryOutput = Path.GetFullPath(GetTargetOutputPath(target), _context.ProjectRoot),
            LinkedLibraries = importLibraries
                .Concat(modules.SelectMany(module => module.PublicLibraries.Concat(module.PrivateLibraries)))
                .Select(ResolveLibraryInputPath)
                .Where(path => path != null)
                .Select(path => path!)
                .Distinct(PathComparer)
                .ToList()
        };

        var steps = packagers.SelectMany(packager => packager.CreatePackageSteps(request)).ToList();
        if (steps.Count == 0)
        {
            return;
        }

        var earlierActions = graph.Actions.ToList();
        var producedFiles = new HashSet<string>(
            earlierActions.SelectMany(action => action.Outputs).Select(output => Path.GetFullPath(output.Path)),
            PathComparer);

        BuildAction? previous = null;
        for (var stepIndex = 0; stepIndex < steps.Count; stepIndex++)
        {
            var action = CreatePackageAction(target.Name, steps[stepIndex], stepIndex, producedFiles);
            graph.AddAction(action);

            foreach (var dependency in earlierActions)
            {
                action.Dependencies.Add(dependency);
                dependency.Dependents.Add(action);
            }

            if (previous != null)
            {
                action.Dependencies.Add(previous);
                previous.Dependents.Add(action);
            }

            producedFiles.UnionWith(steps[stepIndex].Outputs.Select(path => Path.GetFullPath(path)));
            previous = action;
        }
    }

    /// <summary>
    /// A packaging action. Its content state covers the command, environment and the list of inputs; inputs that
    /// no action of this graph produces also contribute their size and write time. Inputs that an earlier action
    /// produces (the linked binary) are compared by timestamp only, because their content changes during the
    /// build; content-hashing staged data would also make every build read all of it.
    /// </summary>
    private BuildAction CreatePackageAction(string targetName, BuildStep step, int stepIndex, IReadOnlySet<string> producedFiles)
    {
        var environment = new Dictionary<string, string>(_toolchain.Environment);
        foreach (var (key, value) in step.Environment)
        {
            environment[key] = value;
        }

        var inputPaths = step.Inputs
            .Select(path => Path.GetFullPath(path, _context.ProjectRoot))
            .Distinct(PathComparer)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
        var inputState = string.Join("\n", inputPaths.Select(path =>
        {
            if (producedFiles.Contains(path))
            {
                return $"{path}|built";
            }

            var file = new FileInfo(path);
            return file.Exists ? $"{path}|{file.Length}|{file.LastWriteTimeUtc.Ticks}" : $"{path}|missing";
        }));
        var environmentState = string.Join(
            "\n",
            environment.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}"));
        var statePath = Path.Combine(_intermediateDirectory, "BuildSteps", $"{targetName}.package.{stepIndex}.inputs.state");

        var inputs = inputPaths.Select(path => new FileItem { Path = path }).ToList();
        inputs.Add(WriteContentState(
            statePath,
            _digestCalculator.ComputeDigest(
                $"package-step-v1\n{step.Command}\n{step.WorkingDirectory}\n{environmentState}\n{inputState}").ToString()));

        var outputs = step.Outputs.Select(path => Path.GetFullPath(path, _context.ProjectRoot)).ToList();
        return new BuildAction
        {
            Id = GenerateActionId(),
            Type = ActionType.Custom,
            Description = step.Description,
            CommandLine = step.Command,
            ManagedAction = step.ManagedAction,
            WorkingDirectory = step.WorkingDirectory ?? _context.ProjectRoot,
            Inputs = inputs,
            Outputs = outputs.Select(path => new FileItem { Path = path }).ToList(),
            Environment = environment,
            CanExecuteRemotely = false,
            EstimatedDuration = TimeSpan.FromSeconds(10),
            ContinueOnError = step.ContinueOnError,
            ModuleName = "Target:package",
            SuccessfulExecutionCallback = _ =>
            {
                _inputSnapshot.Invalidate(outputs);
                return Task.CompletedTask;
            }
        };
    }

    private string GetTargetOutputPath(TargetRules target)
    {
        var extension = target.Type switch
        {
            TargetType.Executable => _toolchain.ExecutableExtension,
            TargetType.SharedLibrary => _toolchain.SharedLibraryExtension,
            TargetType.StaticLibrary => _toolchain.StaticLibraryExtension,
            _ => ""
        };

        return Path.Combine(target.OutputDirectory ?? _context.OutputDirectory, (target.OutputName ?? target.Name) + extension);
    }
}
