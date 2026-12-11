// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Graph;

public sealed partial class ActionGraphBuilder
{
    /// <summary>
    /// Library targets the target being built absorbs (<see cref="ModuleOwnershipResolver.Plan.AbsorbedTargets"/>):
    /// a monolithic target compiles their modules and stages their target-level runtime files too.
    /// </summary>
    public IReadOnlyList<TargetRules> AbsorbedTargets { get; init; } = [];

    /// <summary>
    /// Adds a copy action for each runtime file the target, the library targets it absorbs and the modules it
    /// compiles stage (<see cref="RuntimeDependencyList.Files"/>). Modules imported from library targets are staged
    /// by those targets.
    /// </summary>
    private void BuildStagingActions(ActionGraph graph, TargetRules target, IReadOnlyList<ModuleRules> compiledModules)
    {
        var runtimeFiles = compiledModules
            .SelectMany(module => module.RuntimeDependencies.Files.Select(file => (Owner: module.Name, File: file)))
            .Concat(AbsorbedTargets.Append(target).SelectMany(owner =>
                owner.RuntimeDependencies.Files.Select(file => (Owner: $"Target:{owner.Name}", File: file))))
            .ToList();
        if (runtimeFiles.Count == 0)
        {
            return;
        }

        var outputDirectory = Path.GetFullPath(target.OutputDirectory ?? _context.OutputDirectory, _context.ProjectRoot);
        foreach (var file in RuntimeFileStaging.Resolve(runtimeFiles, _context.ProjectRoot, outputDirectory))
        {
            graph.AddAction(CreateStageAction(file, outputDirectory));
        }
    }

    private BuildAction CreateStageAction(StagedFile file, string outputDirectory)
    {
        // The source's path, size and time stamp: a replaced source is copied again even if its time stamp is older.
        // They also stand in for its contents in the action digest, so large staged files are not read every build.
        var source = new FileInfo(file.Source);
        var sourceState = source.Exists ? $"{source.Length}|{source.LastWriteTimeUtc.Ticks}" : "missing";
        var sourceDigest = source.Exists
            ? _digestCalculator.ComputeDigest($"stage-source-v1\n{file.Source}|{sourceState}")
            : (ContentDigest?)null;
        var destinationDigest = _digestCalculator.ComputeDigest(file.Destination).ToString();
        var statePath = Path.Combine(_intermediateDirectory, "Stage",
            $"{destinationDigest[..Math.Min(16, destinationDigest.Length)]}.{Path.GetFileName(file.Destination)}.state");

        return new BuildAction
        {
            Id = GenerateActionId(),
            Type = ActionType.Copy,
            Description = $"Stage {Path.GetRelativePath(outputDirectory, file.Destination)}",
            CommandLine = $"stage \"{file.Source}\" \"{file.Destination}\"",
            ManagedAction = (_, _) => Task.FromResult(RuntimeFileStaging.Copy(file)),
            WorkingDirectory = _context.ProjectRoot,
            Inputs =
            [
                new FileItem { Path = file.Source, Digest = sourceDigest },
                WriteContentState(statePath, $"stage-v1\n{file.Source}|{sourceState}\n{file.Destination}")
            ],
            Outputs = [new FileItem { Path = file.Destination }],
            ModuleName = file.Owner,
            CanExecuteRemotely = false,
            EstimatedDuration = TimeSpan.FromMilliseconds(100),
            SuccessfulExecutionCallback = _ =>
            {
                _inputSnapshot.Invalidate([file.Destination]);
                return Task.CompletedTask;
            }
        };
    }
}
