// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Where a module's objects, PCH, unity files and compile state go. With isolated target intermediates (real
/// builds), a module's files are keyed by the module and a hash of its compile settings
/// (<c>Intermediate/&lt;folder&gt;/Modules/&lt;Module&gt;-&lt;hash&gt;</c>) instead of by target: targets that
/// compile a module the same way share its objects, and targets that compile it differently keep separate ones.
/// Target-level files (link and build-step state) stay under <c>Targets/&lt;target&gt;</c>.
/// </summary>
public sealed partial class ActionGraphBuilder
{
    private readonly ConcurrentDictionary<string, string> _moduleDirectories = new(StringComparer.Ordinal);

    /// <summary>
    /// The intermediate folder of each module that <paramref name="target"/> compiles, as
    /// <see cref="Build(TargetRules, IReadOnlyList{ModuleRules}, IReadOnlyList{ModuleRules}, IReadOnlyList{string})"/>
    /// would use it. Targets of one build that share a folder must not build at the same time.
    /// </summary>
    public IReadOnlyList<string> GetModuleIntermediateDirectories(
        TargetRules target,
        IReadOnlyList<ModuleRules> compileModules,
        IReadOnlyList<ModuleRules> referencedModules)
    {
        _moduleDict = referencedModules.ToDictionary(module => module.Name);
        return compileModules
            .Select(module => _isolateTargetIntermediates
                ? GetSharedModuleDirectory(GetModuleCompileSettings(module, target))
                : Path.Combine(_context.IntermediateDirectory, module.Name))
            .ToList();
    }

    /// <summary>
    /// The settings <paramref name="target"/> compiles <paramref name="module"/> with.
    /// </summary>
    internal ModuleCompileSettings GetModuleCompileSettings(ModuleRules module, TargetRules target)
    {
        var pchHeader = module.PrecompiledHeaderFile ?? module.SharedPCHHeaderFile;
        var usesPch = _context.UsePCH && target.UsePCHFiles && module.PCHUsage is not (PCHUsage.None or PCHUsage.NoPCHs) &&
            !string.IsNullOrEmpty(pchHeader);
        var usesUnity = _unityBuildProvider != null && _context.UseUnityBuild && ModuleSourceFiles.UsesUnityBuild(module, target);
        var languageSettings = ModuleLanguageSettings.Resolve(module, target);
        var codeGeneration = target.GetCodeGenerationSettings();

        return ModuleCompileSettings.Create(module.Name,
        [
            ("IncludePaths", BuildIncludePaths(module)),
            ("Definitions", BuildDefinitions(module, target)),
            ("CppStandard", [languageSettings.CppStandard.ToString()]),
            ("Optimization", [GetOptimizationLevel(module, target).ToString()]),
            ("WarningLevel", [languageSettings.WarningLevel.ToString()]),
            ("TreatWarningsAsErrors", [languageSettings.TreatWarningsAsErrors.ToString()]),
            ("EnableRTTI", [module.EnableRTTI.ToString()]),
            ("EnableExceptions", [module.EnableExceptions.ToString()]),
            ("GenerateDebugInfo", [target.GenerateDebugInfo.ToString()]),
            ("AdditionalCompilerFlags", module.AdditionalCompilerFlags),
            ("PrecompiledHeader", usesPch ? [pchHeader!] : []),
            ("UnityBuild", [usesUnity ? target.UseAdaptiveUnityBuild ? "Adaptive" : "On" : "Off"]),
            // The code generation settings that change compiler flags; the subsystem and app bundle only affect links.
            ("CodeGeneration",
            [
                $"HideSymbolsByDefault={codeGeneration.HideSymbolsByDefault}",
                $"Sanitizers={codeGeneration.Sanitizers}",
                $"LinkTimeOptimization={codeGeneration.LinkTimeOptimization}",
                $"ProfileGuidedOptimization={codeGeneration.ProfileGuidedOptimization}",
                $"ProfilePath={codeGeneration.ProfilePath}",
                $"Coverage={codeGeneration.Coverage}",
                $"UniversalBinary={codeGeneration.UniversalBinary}",
                $"StaticRuntimeLibrary={codeGeneration.StaticRuntimeLibrary}"
            ])
        ]);
    }

    /// <summary>
    /// Chooses the module's intermediate folder for this target before its actions are created, and warns when
    /// another target of the same build compiles the module with different settings.
    /// </summary>
    private void ResolveModuleDirectory(ActionGraph graph, ModuleRules module, TargetRules target)
    {
        if (!_isolateTargetIntermediates)
        {
            return;
        }

        var settings = GetModuleCompileSettings(module, target);
        _moduleDirectories[module.Name] = GetSharedModuleDirectory(settings);
        if (_session != null)
        {
            foreach (var diagnostic in _session.RegisterModuleSettings(target.Name, settings, module.RuleFilePath))
            {
                graph.AddDiagnostic(diagnostic);
            }
        }
    }

    private string GetModuleIntermediateDirectory(ModuleRules module)
    {
        return _moduleDirectories.TryGetValue(module.Name, out var directory)
            ? directory
            : Path.Combine(_intermediateDirectory, module.Name);
    }

    private string GetSharedModuleDirectory(ModuleCompileSettings settings)
    {
        return Path.GetFullPath(Path.Combine(_context.IntermediateDirectory, "Modules", settings.FolderName));
    }
}
