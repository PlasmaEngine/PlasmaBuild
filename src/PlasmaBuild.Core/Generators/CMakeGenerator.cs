// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Generators;

/// <summary>
/// Selects whether generated CMake targets compile natively or delegate builds to PlasmaBuild.
/// </summary>
public enum CMakeBuildBackend
{
    Native,
    PlasmaBuild
}

/// <summary>
/// Rules evaluated for one build configuration. CMake describes every configuration in one project, so settings
/// that differ between configurations are emitted per configuration.
/// </summary>
public sealed class CMakeConfigurationRules
{
    public required IReadOnlyList<TargetRules> Targets { get; init; }
    public required IReadOnlyList<ModuleRules> Modules { get; init; }
}

/// <summary>
/// Generates a standalone CMake project that mirrors PlasmaBuild target and module ownership.
/// </summary>
public sealed class CMakeGenerator
{
    private readonly string _projectRoot;
    private readonly CMakeBuildBackend _buildBackend;
    private readonly StringComparer _pathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    // Rules of each configuration, by name, while a project is generated. Null when only the context's
    // configuration was evaluated.
    private IReadOnlyDictionary<BuildConfiguration, ConfigurationLookup>? _configurations;

    private sealed record ConfigurationLookup(
        IReadOnlyDictionary<string, TargetRules> Targets,
        IReadOnlyDictionary<string, ModuleRules> Modules);

    public CMakeGenerator(
        string projectRoot,
        CMakeBuildBackend buildBackend = CMakeBuildBackend.Native)
    {
        _projectRoot = Path.GetFullPath(projectRoot);
        _buildBackend = buildBackend;
    }

    /// <summary>
    /// Generates and writes a CMakeLists.txt for the selected targets and their build dependencies.
    /// </summary>
    /// <remarks>
    /// With rules evaluated for each configuration, include paths, definitions and compiler flags that differ between
    /// configurations are emitted for their configuration only. Without them, every configuration uses the rules of
    /// the context.
    /// </remarks>
    public async Task GenerateAsync(
        string projectName,
        BuildContext context,
        IReadOnlyList<TargetRules> selectedTargets,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules,
        IReadOnlyDictionary<BuildConfiguration, CMakeConfigurationRules>? configurationRules = null,
        CancellationToken cancellationToken = default)
    {
        var contents = Generate(projectName, context, selectedTargets, allTargets, allModules, configurationRules);
        await File.WriteAllTextAsync(
            Path.Combine(_projectRoot, "CMakeLists.txt"),
            contents,
            cancellationToken);
    }

    /// <summary>
    /// Generates CMake source without writing it to disk.
    /// </summary>
    public string Generate(
        string projectName,
        BuildContext context,
        IReadOnlyList<TargetRules> selectedTargets,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules,
        IReadOnlyDictionary<BuildConfiguration, CMakeConfigurationRules>? configurationRules = null)
    {
        _configurations = configurationRules?.ToDictionary(
            entry => entry.Key,
            entry => new ConfigurationLookup(
                entry.Value.Targets.DistinctBy(target => target.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(target => target.Name, StringComparer.OrdinalIgnoreCase),
                entry.Value.Modules.DistinctBy(module => module.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(module => module.Name, StringComparer.OrdinalIgnoreCase)));
        try
        {
            return GenerateProject(projectName, context, selectedTargets, allTargets, allModules);
        }
        finally
        {
            _configurations = null;
        }
    }

    private string GenerateProject(
        string projectName,
        BuildContext context,
        IReadOnlyList<TargetRules> selectedTargets,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyList<ModuleRules> allModules)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectName);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(selectedTargets);
        ArgumentNullException.ThrowIfNull(allTargets);
        ArgumentNullException.ThrowIfNull(allModules);

        if (selectedTargets.Count == 0)
        {
            throw new InvalidOperationException("At least one target is required to generate CMake files.");
        }

        var buildTargets = CollectBuildTargets(selectedTargets, allTargets);
        var plans = buildTargets.ToDictionary(
            target => target.Name,
            target => ModuleOwnershipResolver.Resolve(target, allTargets, allModules),
            StringComparer.OrdinalIgnoreCase);
        var usedModules = plans.Values
            .SelectMany(plan => plan.ReferencedModules)
            .DistinctBy(module => module.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var sourcesByModule = usedModules.ToDictionary(
            module => module.Name,
            module => CollectSources(module, context.Platform),
            StringComparer.OrdinalIgnoreCase);

        var sb = new StringBuilder();
        sb.AppendLine("# Generated by Plasma Build System");
        sb.AppendLine("# Changes to this file will be overwritten.");
        sb.AppendLine("cmake_minimum_required(VERSION 3.21)");
        EmitConfigurationSetup(sb);
        sb.AppendLine($"project({MakeIdentifier(projectName)} LANGUAGES C CXX)");
        sb.AppendLine();
        sb.AppendLine("set(CMAKE_C_STANDARD 17)");
        sb.AppendLine("set(CMAKE_C_STANDARD_REQUIRED ON)");
        sb.AppendLine("set(CMAKE_CXX_STANDARD 20)");
        sb.AppendLine("set(CMAKE_CXX_STANDARD_REQUIRED ON)");
        sb.AppendLine("set(CMAKE_EXPORT_COMPILE_COMMANDS ON)");
        sb.AppendLine("set(CMAKE_WINDOWS_EXPORT_ALL_SYMBOLS ON)");
        sb.AppendLine();
        EmitConfigurationFlags(sb);

        if (_buildBackend == CMakeBuildBackend.PlasmaBuild)
        {
            EmitPlasmaBuildDiscovery(sb);

            var ideFilesByModule = usedModules.ToDictionary(
                module => module.Name,
                module => CollectIdeFiles(module, context.Platform),
                StringComparer.OrdinalIgnoreCase);
            foreach (var target in buildTargets)
            {
                EmitPlasmaBuildProxyTarget(
                    sb,
                    context,
                    target,
                    plans[target.Name],
                    ideFilesByModule,
                    sourcesByModule);
            }

            EmitPlasmaBuildAggregateTarget(sb, context, selectedTargets);
            return sb.ToString();
        }

        foreach (var module in usedModules.Where(module => sourcesByModule[module.Name].Count == 0))
        {
            EmitInterfaceModule(sb, module);
        }

        foreach (var target in buildTargets)
        {
            EmitBuildTarget(
                sb,
                context,
                target,
                plans[target.Name],
                allTargets,
                sourcesByModule);
        }

        return sb.ToString();
    }

    private static IReadOnlyList<TargetRules> CollectBuildTargets(
        IReadOnlyList<TargetRules> selectedTargets,
        IReadOnlyList<TargetRules> allTargets)
    {
        var result = new List<TargetRules>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var selectedTarget in selectedTargets)
        {
            foreach (var buildTarget in TargetDependencyResolver.ResolveBuildOrder(selectedTarget, allTargets))
            {
                if (names.Add(buildTarget.Name))
                {
                    result.Add(buildTarget);
                }
            }
        }

        return result;
    }

    // Sources the build compiles for the platform: C and C++ files outside Platforms/<Name>/ folders of other platforms.
    private IReadOnlyList<string> CollectSources(ModuleRules module, TargetPlatform platform) =>
        CollectModuleFiles(module, platform, extension => extension is ".c" or ".cc" or ".cpp" or ".cxx");

    private IReadOnlyList<string> CollectIdeFiles(ModuleRules module, TargetPlatform platform) =>
        CollectModuleFiles(module, platform, extension => extension is
            ".c" or ".cc" or ".cpp" or ".cxx" or
            ".h" or ".hh" or ".hpp" or ".hxx" or ".inl" or ".inc");

    private IReadOnlyList<string> CollectModuleFiles(ModuleRules module, TargetPlatform platform, Func<string, bool> includeExtension)
    {
        var sourceDirectory = GetModuleSourceDirectory(module);
        if (!Directory.Exists(sourceDirectory))
        {
            return [];
        }

        return Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories)
            .Where(path => includeExtension(Path.GetExtension(path).ToLowerInvariant()))
            .Where(path => PlatformFolders.IsIncludedForPlatform(Path.GetRelativePath(sourceDirectory, path), platform))
            .OrderBy(path => path, _pathComparer)
            .ToList();
    }

    private void EmitPlasmaBuildDiscovery(StringBuilder sb)
    {
        sb.AppendLine("# Rider uses CMake for its code model; PlasmaBuild remains the build backend.");
        sb.AppendLine("set(PLASMABUILD_EXECUTABLE \"${PLASMABUILD_EXECUTABLE}\" CACHE FILEPATH \"Path to the PlasmaBuild executable\")");
        sb.AppendLine("if(NOT PLASMABUILD_EXECUTABLE)");
        sb.AppendLine("    if(DEFINED ENV{PLASMABUILD_EXECUTABLE} AND NOT \"$ENV{PLASMABUILD_EXECUTABLE}\" STREQUAL \"\")");
        sb.AppendLine("        set(PLASMABUILD_EXECUTABLE \"$ENV{PLASMABUILD_EXECUTABLE}\")");
        sb.AppendLine("    elseif(DEFINED ENV{PLASMA_BUILD_DIR} AND EXISTS \"$ENV{PLASMA_BUILD_DIR}/plasmabuild.exe\")");
        sb.AppendLine("        set(PLASMABUILD_EXECUTABLE \"$ENV{PLASMA_BUILD_DIR}/plasmabuild.exe\")");
        sb.AppendLine("    elseif(DEFINED ENV{PLASMA_BUILD_DIR} AND EXISTS \"$ENV{PLASMA_BUILD_DIR}/plasmabuild\")");
        sb.AppendLine("        set(PLASMABUILD_EXECUTABLE \"$ENV{PLASMA_BUILD_DIR}/plasmabuild\")");
        sb.AppendLine("    elseif(EXISTS \"${CMAKE_CURRENT_SOURCE_DIR}/Data/Tools/PlasmaBuild/plasmabuild.exe\")");
        sb.AppendLine("        set(PLASMABUILD_EXECUTABLE \"${CMAKE_CURRENT_SOURCE_DIR}/Data/Tools/PlasmaBuild/plasmabuild.exe\")");
        sb.AppendLine("    elseif(EXISTS \"${CMAKE_CURRENT_SOURCE_DIR}/Data/Tools/PlasmaBuild/plasmabuild\")");
        sb.AppendLine("        set(PLASMABUILD_EXECUTABLE \"${CMAKE_CURRENT_SOURCE_DIR}/Data/Tools/PlasmaBuild/plasmabuild\")");
        sb.AppendLine("    else()");
        sb.AppendLine("        find_program(PLASMABUILD_DISCOVERED_EXECUTABLE NAMES plasmabuild plasmabuild.exe)");
        sb.AppendLine("        set(PLASMABUILD_EXECUTABLE \"${PLASMABUILD_DISCOVERED_EXECUTABLE}\")");
        sb.AppendLine("    endif()");
        sb.AppendLine("endif()");
        sb.AppendLine("if(NOT PLASMABUILD_EXECUTABLE OR PLASMABUILD_EXECUTABLE MATCHES \"-NOTFOUND$\")");
        sb.AppendLine("    message(FATAL_ERROR \"PlasmaBuild was not found. Set PLASMABUILD_EXECUTABLE in the Rider CMake profile.\")");
        sb.AppendLine("endif()");
        sb.AppendLine("message(STATUS \"PlasmaBuild backend: ${PLASMABUILD_EXECUTABLE}\")");
        sb.AppendLine();
    }

    private void EmitPlasmaBuildProxyTarget(
        StringBuilder sb,
        BuildContext context,
        TargetRules target,
        ModuleOwnershipResolver.Plan plan,
        IReadOnlyDictionary<string, IReadOnlyList<string>> ideFilesByModule,
        IReadOnlyDictionary<string, IReadOnlyList<string>> sourcesByModule)
    {
        var targetName = MakeIdentifier(target.Name);
        var referencedModules = plan.ReferencedModules.ToDictionary(
            module => module.Name,
            StringComparer.OrdinalIgnoreCase);

        sb.AppendLine($"# PlasmaBuild-backed Rider target: {target.Name}");
        foreach (var module in plan.CompileModules)
        {
            var ideTarget = MakeIdentifier($"pb_ide_{target.Name}_{module.Name}");
            var ideFiles = ideFilesByModule[module.Name];
            if (sourcesByModule[module.Name].Count == 0)
            {
                EmitIdeInterfaceModule(sb, context, target, module, referencedModules, ideTarget, ideFiles);
            }
            else
            {
                EmitObjectLibrary(
                    sb,
                    context,
                    target,
                    module,
                    referencedModules,
                    ideTarget,
                    ideFiles,
                    ideOnly: true);
            }
        }

        EmitPlasmaBuildCommandTarget(sb, context, target, targetName, "build", clean: false);
        EmitPlasmaBuildCommandTarget(sb, context, target, $"{targetName}_Rebuild", "build", clean: true);
        EmitPlasmaBuildCommandTarget(sb, context, target, $"{targetName}_Clean", "clean", clean: false);

        if (target.Type == TargetType.Executable)
        {
            var executablePath = GetTargetExecutablePath(context, target, "$<CONFIG>");
            sb.AppendLine($"set_target_properties({targetName} PROPERTIES");
            sb.AppendLine($"    VS_DEBUGGER_COMMAND {FormatAbsolutePath(executablePath)}");
            sb.AppendLine($"    VS_DEBUGGER_WORKING_DIRECTORY {FormatAbsolutePath(_projectRoot)}");
            sb.AppendLine(")");
            sb.AppendLine($"add_custom_target({targetName}_Run");
            sb.AppendLine($"    COMMAND {FormatAbsolutePath(executablePath)}");
            sb.AppendLine($"    DEPENDS {targetName}");
            sb.AppendLine($"    WORKING_DIRECTORY {FormatAbsolutePath(_projectRoot)}");
            sb.AppendLine($"    COMMENT {Quote($"Running {target.Name}")}");
            sb.AppendLine("    USES_TERMINAL");
            sb.AppendLine("    VERBATIM");
            sb.AppendLine(")");
        }

        sb.AppendLine();
    }

    private void EmitIdeInterfaceModule(
        StringBuilder sb,
        BuildContext context,
        TargetRules target,
        ModuleRules module,
        IReadOnlyDictionary<string, ModuleRules> referencedModules,
        string ideTarget,
        IReadOnlyList<string> ideFiles)
    {
        sb.AppendLine($"add_library({ideTarget} INTERFACE)");
        EmitListCommand(
            sb,
            "target_sources",
            ideTarget,
            "INTERFACE",
            ideFiles.Select(FormatAbsolutePath));
        EmitListCommand(
            sb,
            "target_include_directories",
            ideTarget,
            "INTERFACE",
            BuildIncludePaths(target, module, referencedModules));
        EmitListCommand(
            sb,
            "target_compile_definitions",
            ideTarget,
            "INTERFACE",
            BuildDefinitions(context, target, module, referencedModules));
        EmitListCommand(
            sb,
            "target_compile_options",
            ideTarget,
            "INTERFACE",
            BuildAdditionalCompilerFlags(target, module, referencedModules)
                .Concat(BuildForcedIncludeOptions(context, module))
                .Concat(BuildConfigurationCompilerOptions(target, module)));
        sb.AppendLine($"target_compile_features({ideTarget} INTERFACE c_std_{GetCStandard(module.CStandard)} cxx_std_{GetCppStandard(module.CppStandard)})");
        sb.AppendLine();
    }

    private void EmitPlasmaBuildCommandTarget(
        StringBuilder sb,
        BuildContext context,
        TargetRules target,
        string cmakeTargetName,
        string command,
        bool clean)
    {
        sb.AppendLine($"add_custom_target({cmakeTargetName}");
        EmitPlasmaBuildInvocation(sb, context, target, command, clean);
        sb.AppendLine($"    WORKING_DIRECTORY {FormatAbsolutePath(_projectRoot)}");
        sb.AppendLine($"    COMMENT {Quote($"PlasmaBuild {command}: {target.Name}")}");
        sb.AppendLine("    USES_TERMINAL");
        sb.AppendLine("    VERBATIM");
        sb.AppendLine(")");
    }

    private static void EmitPlasmaBuildInvocation(
        StringBuilder sb,
        BuildContext context,
        TargetRules target,
        string command,
        bool clean)
    {
        sb.AppendLine($"    COMMAND \"${{PLASMABUILD_EXECUTABLE}}\" {command} {Quote(target.Name)}");
        sb.AppendLine($"        --platform {Quote(context.Platform.ToString())}");
        if (command == "build")
        {
            sb.AppendLine($"        --arch {Quote(context.Architecture.ToString())}");
        }
        sb.AppendLine("        --configuration \"$<CONFIG>\"");
        if (clean)
        {
            sb.AppendLine("        --clean");
        }
        if (command == "build")
        {
            sb.AppendLine("        --diagnostics-format visualstudio");
        }
    }

    private void EmitPlasmaBuildAggregateTarget(
        StringBuilder sb,
        BuildContext context,
        IReadOnlyList<TargetRules> selectedTargets)
    {
        var enabledTargets = selectedTargets
            .Where(target => target.Enabled)
            .DistinctBy(target => target.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        sb.AppendLine("add_custom_target(PlasmaBuild_All ALL");
        foreach (var target in enabledTargets)
        {
            EmitPlasmaBuildInvocation(sb, context, target, "build", clean: false);
        }
        sb.AppendLine($"    WORKING_DIRECTORY {FormatAbsolutePath(_projectRoot)}");
        sb.AppendLine("    COMMENT \"Building selected targets with PlasmaBuild\"");
        sb.AppendLine("    USES_TERMINAL");
        sb.AppendLine("    VERBATIM");
        sb.AppendLine(")");

        var ruleFiles = Directory.EnumerateFiles(_projectRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !RuleFileSearch.IsExcluded(_projectRoot, path))
            .Where(path => path.EndsWith(".module.cs", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith(".target.cs", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith(".workspace.cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, _pathComparer)
            .ToList();
        if (ruleFiles.Count > 0)
        {
            sb.AppendLine("add_custom_target(PlasmaBuild_Rules SOURCES");
            foreach (var ruleFile in ruleFiles)
            {
                sb.AppendLine($"    {FormatAbsolutePath(ruleFile)}");
            }
            sb.AppendLine(")");
        }
    }

    private string GetTargetExecutablePath(
        BuildContext context,
        TargetRules target,
        string configuration)
    {
        var outputDirectory = target.OutputDirectory ?? GetConfigurationOutputDirectory(context, configuration);
        return Path.Combine(outputDirectory, TargetOutputFiles.GetFileName(target, context.Platform));
    }

    private void EmitInterfaceModule(StringBuilder sb, ModuleRules module)
    {
        var moduleTarget = MakeIdentifier(module.Name);
        sb.AppendLine($"# Source-less module: {module.Name}");
        sb.AppendLine($"add_library({moduleTarget} INTERFACE)");

        var includePaths = GetPublicIncludePaths(module);
        EmitListCommand(sb, "target_include_directories", moduleTarget, "INTERFACE", includePaths);
        EmitListCommand(
            sb,
            "target_compile_definitions",
            moduleTarget,
            "INTERFACE",
            module.PublicDefinitions.Select(Quote));

        var libraries = module.PublicLibraries
            .Concat(module.PrivateLibraries)
            .Concat(module.PublicSystemLibraries)
            .Select(FormatLinkItem);
        EmitListCommand(sb, "target_link_libraries", moduleTarget, "INTERFACE", libraries);
        EmitFrameworkOptions(sb, moduleTarget, "INTERFACE", module.PublicFrameworks);
        sb.AppendLine();
    }

    private void EmitBuildTarget(
        StringBuilder sb,
        BuildContext context,
        TargetRules target,
        ModuleOwnershipResolver.Plan plan,
        IReadOnlyList<TargetRules> allTargets,
        IReadOnlyDictionary<string, IReadOnlyList<string>> sourcesByModule)
    {
        var targetName = MakeIdentifier(target.Name);
        var objectTargets = new List<string>();
        var referencedModules = plan.ReferencedModules.ToDictionary(
            module => module.Name,
            StringComparer.OrdinalIgnoreCase);

        sb.AppendLine($"# Target: {target.Name}");
        foreach (var module in plan.CompileModules)
        {
            var sources = sourcesByModule[module.Name];
            if (sources.Count == 0)
            {
                continue;
            }

            var objectTarget = MakeIdentifier($"pb_obj_{target.Name}_{module.Name}");
            objectTargets.Add(objectTarget);
            EmitObjectLibrary(sb, context, target, module, referencedModules, objectTarget, sources);
        }

        if (target.Type == TargetType.HeaderOnly)
        {
            sb.AppendLine($"add_library({targetName} INTERFACE)");
            EmitTargetDependencies(sb, targetName, "INTERFACE", target, plan, allTargets);
            sb.AppendLine();
            return;
        }

        if (objectTargets.Count == 0)
        {
            throw new InvalidOperationException(
                $"Target '{target.Name}' has no native source files after module ownership resolution.");
        }

        var command = target.Type switch
        {
            TargetType.Executable => "add_executable",
            TargetType.StaticLibrary => "add_library",
            TargetType.SharedLibrary => "add_library",
            _ => throw new InvalidOperationException($"Unsupported target type '{target.Type}'.")
        };
        var typeArgument = target.Type switch
        {
            TargetType.StaticLibrary => " STATIC",
            TargetType.SharedLibrary => " SHARED",
            _ => string.Empty
        };

        sb.AppendLine($"{command}({targetName}{typeArgument}");
        foreach (var objectTarget in objectTargets)
        {
            sb.AppendLine($"    $<TARGET_OBJECTS:{objectTarget}>");
        }
        sb.AppendLine(")");

        var sourcefulModules = plan.CompileModules.Where(module => sourcesByModule[module.Name].Count > 0);
        var sourceLessModules = plan.CompileModules.Where(module => sourcesByModule[module.Name].Count == 0);
        var linkItems = sourceLessModules.Select(module => MakeIdentifier(module.Name))
            .Concat(sourcefulModules.SelectMany(module =>
                module.PublicLibraries
                    .Concat(module.PrivateLibraries)
                    .Concat(module.PublicSystemLibraries)
                    .Select(FormatLinkItem)))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        EmitListCommand(sb, "target_link_libraries", targetName, "PRIVATE", linkItems);

        var linkerFlags = plan.CompileModules
            .SelectMany(module => module.AdditionalLinkerFlags)
            .Distinct(StringComparer.Ordinal)
            .Select(Quote)
            .Concat(BuildConfigurationLinkerOptions(target));
        EmitListCommand(sb, "target_link_options", targetName, "PRIVATE", linkerFlags);
        EmitFrameworkOptions(
            sb,
            targetName,
            "PRIVATE",
            plan.CompileModules.SelectMany(module => module.PublicFrameworks));

        EmitTargetProperties(sb, context, target, targetName);
        EmitTargetDependencies(sb, targetName, "PRIVATE", target, plan, allTargets);
        EmitBuildSteps(sb, targetName, "PRE_BUILD", target.PreBuildSteps);
        EmitBuildSteps(sb, targetName, "POST_BUILD", target.PostBuildSteps);
        sb.AppendLine();
    }

    private void EmitObjectLibrary(
        StringBuilder sb,
        BuildContext context,
        TargetRules target,
        ModuleRules module,
        IReadOnlyDictionary<string, ModuleRules> referencedModules,
        string objectTarget,
        IReadOnlyList<string> sources,
        bool ideOnly = false)
    {
        sb.AppendLine($"add_library({objectTarget} OBJECT{(ideOnly ? " EXCLUDE_FROM_ALL" : string.Empty)}");
        foreach (var source in sources)
        {
            sb.AppendLine($"    {FormatAbsolutePath(source)}");
        }
        sb.AppendLine(")");

        var includePaths = BuildIncludePaths(target, module, referencedModules);
        EmitListCommand(sb, "target_include_directories", objectTarget, "PRIVATE", includePaths);

        var definitions = BuildDefinitions(context, target, module, referencedModules);
        EmitListCommand(sb, "target_compile_definitions", objectTarget, "PRIVATE", definitions);

        var compilerOptions = BuildAdditionalCompilerFlags(target, module, referencedModules)
            .Concat(BuildForcedIncludeOptions(context, module))
            .Concat(BuildConfigurationCompilerOptions(target, module));
        EmitListCommand(sb, "target_compile_options", objectTarget, "PRIVATE", compilerOptions);

        sb.AppendLine($"set_target_properties({objectTarget} PROPERTIES");
        sb.AppendLine($"    C_STANDARD {GetCStandard(module.CStandard)}");
        sb.AppendLine("    C_STANDARD_REQUIRED ON");
        sb.AppendLine($"    CXX_STANDARD {GetCppStandard(module.CppStandard)}");
        sb.AppendLine("    CXX_STANDARD_REQUIRED ON");
        sb.AppendLine("    POSITION_INDEPENDENT_CODE ON");
        sb.AppendLine($"    UNITY_BUILD {ToCMakeBoolean(!ideOnly && (module.UseUnityBuild ?? target.UseUnityBuild))}");
        sb.AppendLine(")");

        var pchHeader = module.PrecompiledHeaderFile ?? module.SharedPCHHeaderFile;
        if (!ideOnly && context.UsePCH && target.UsePCHFiles &&
            module.PCHUsage is not PCHUsage.None and not PCHUsage.NoPCHs &&
            !string.IsNullOrWhiteSpace(pchHeader))
        {
            var fullPchPath = ResolveModulePath(module, pchHeader);
            if (File.Exists(fullPchPath))
            {
                EmitListCommand(
                    sb,
                    "target_precompile_headers",
                    objectTarget,
                    "PRIVATE",
                    [Quote($"$<$<COMPILE_LANGUAGE:CXX>:{FormatAbsolutePathValue(fullPchPath)}>")]);
            }
        }

        sb.AppendLine();
    }

    private IReadOnlyList<string> BuildIncludePaths(
        TargetRules target,
        ModuleRules module,
        IReadOnlyDictionary<string, ModuleRules> referencedModules) =>
        EvaluateByConfiguration(
            target,
            module,
            referencedModules,
            (configTarget, configModule, configModules) => new ModuleCompileEnvironment(_projectRoot, configModules.Values)
                .GetIncludePaths(configModule)
                .Select(path => Path.GetFullPath(path)),
            FormatAbsolutePathValue,
            _pathComparer);

    /// <summary>
    /// Definitions of a module, quoted. One CMake project serves every configuration, so the configuration definition
    /// and rule definitions that differ between configurations are generator expressions.
    /// </summary>
    private IReadOnlyList<string> BuildDefinitions(
        BuildContext context,
        TargetRules target,
        ModuleRules module,
        IReadOnlyDictionary<string, ModuleRules> referencedModules)
    {
        var definitions = new List<string> { ModuleCompileEnvironment.GetPlatformDefinition(context.Platform) };
        definitions.AddRange(Enum.GetValues<BuildConfiguration>().Select(configuration =>
            $"$<$<CONFIG:{configuration}>:{ModuleCompileEnvironment.GetConfigurationDefinition(configuration)}>"));
        definitions.AddRange(context.GlobalDefinitions);
        return definitions.Select(Quote)
            .Concat(EvaluateByConfiguration(
                target,
                module,
                referencedModules,
                (configTarget, configModule, configModules) => new ModuleCompileEnvironment(_projectRoot, configModules.Values)
                    .GetRuleDefinitions(configModule, configTarget),
                definition => definition,
                StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private IReadOnlyList<string> BuildAdditionalCompilerFlags(
        TargetRules target,
        ModuleRules module,
        IReadOnlyDictionary<string, ModuleRules> referencedModules) =>
        EvaluateByConfiguration(
            target,
            module,
            referencedModules,
            (_, configModule, _) => configModule.AdditionalCompilerFlags,
            flag => flag,
            StringComparer.Ordinal);

    /// <summary>
    /// Evaluates a module setting for every configuration and returns the quoted CMake values: values all
    /// configurations share as they are, the others wrapped in a generator expression for the configurations that
    /// have them.
    /// </summary>
    private IReadOnlyList<string> EvaluateByConfiguration(
        TargetRules target,
        ModuleRules module,
        IReadOnlyDictionary<string, ModuleRules> referencedModules,
        Func<TargetRules, ModuleRules, IReadOnlyDictionary<string, ModuleRules>, IEnumerable<string>> evaluate,
        Func<string, string> format,
        IEqualityComparer<string> comparer)
    {
        if (_configurations == null || _configurations.Count == 0)
        {
            return evaluate(target, module, referencedModules).Distinct(comparer).Select(value => Quote(format(value))).ToList();
        }

        var valuesByConfiguration = _configurations.ToDictionary(
            entry => entry.Key,
            entry =>
            {
                var lookup = entry.Value;
                var configModules = referencedModules.ToDictionary(
                    referenced => referenced.Key,
                    referenced => lookup.Modules.GetValueOrDefault(referenced.Key) ?? referenced.Value,
                    StringComparer.OrdinalIgnoreCase);
                return evaluate(
                        lookup.Targets.GetValueOrDefault(target.Name) ?? target,
                        lookup.Modules.GetValueOrDefault(module.Name) ?? module,
                        configModules)
                    .ToHashSet(comparer);
            });

        var result = new List<string>();
        var ordered = evaluate(target, module, referencedModules)
            .Concat(_configurations.Keys.Order().SelectMany(configuration => evaluate(
                _configurations[configuration].Targets.GetValueOrDefault(target.Name) ?? target,
                _configurations[configuration].Modules.GetValueOrDefault(module.Name) ?? module,
                referencedModules.ToDictionary(
                    referenced => referenced.Key,
                    referenced => _configurations[configuration].Modules.GetValueOrDefault(referenced.Key) ?? referenced.Value,
                    StringComparer.OrdinalIgnoreCase))))
            .Distinct(comparer);
        foreach (var value in ordered)
        {
            var configurations = valuesByConfiguration.Where(entry => entry.Value.Contains(value)).Select(entry => entry.Key).Order().ToList();
            if (configurations.Count == valuesByConfiguration.Count)
            {
                result.Add(Quote(format(value)));
            }
            else if (configurations.Count > 0)
            {
                var escaped = format(value).Replace(">", "$<ANGLE-R>", StringComparison.Ordinal);
                result.Add(Quote($"$<$<CONFIG:{string.Join(',', configurations)}>:{escaped}>"));
            }
        }

        return result;
    }

    private IReadOnlyList<string> GetPublicIncludePaths(ModuleRules module)
    {
        var result = new List<string>();
        var sourceDirectory = GetModuleSourceDirectory(module);
        result.Add(FormatAbsolutePath(sourceDirectory));

        var publicDirectory = Path.Combine(sourceDirectory, "Public");
        if (Directory.Exists(publicDirectory))
        {
            result.Add(FormatAbsolutePath(publicDirectory));
        }

        result.AddRange(module.PublicIncludePaths.Select(path =>
            FormatAbsolutePath(ResolveModulePath(module, path))));
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private IEnumerable<string> BuildForcedIncludeOptions(BuildContext context, ModuleRules module)
    {
        foreach (var forcedInclude in module.ForcedIncludes)
        {
            var path = NormalizePath(ResolveModulePath(module, forcedInclude));
            yield return context.Platform == TargetPlatform.Windows
                ? Quote($"/FI{path}")
                : Quote($"SHELL:-include {path}");
        }
    }

    // Optimisation as in PlasmaBuild builds: Debug is not optimised; Development, Release and Shipping are, unless the
    // module sets OptimizeCode. Debug information follows the target's GenerateDebugInfo in every configuration.
    private static IEnumerable<string> BuildConfigurationCompilerOptions(TargetRules target, ModuleRules module)
    {
        yield return module.OptimizeCode switch
        {
            null => "\"$<IF:$<CONFIG:Debug>,${PLASMABUILD_UNOPTIMIZED_OPTIONS},${PLASMABUILD_OPTIMIZED_OPTIONS}>\"",
            OptimizationLevel.Disabled or OptimizationLevel.Debug => "\"${PLASMABUILD_UNOPTIMIZED_OPTIONS}\"",
            _ => "\"${PLASMABUILD_OPTIMIZED_OPTIONS}\""
        };

        if (target.GenerateDebugInfo)
        {
            yield return "\"${PLASMABUILD_DEBUG_INFO_COMPILE_OPTIONS}\"";
        }
    }

    private static IEnumerable<string> BuildConfigurationLinkerOptions(TargetRules target)
    {
        if (target.GenerateDebugInfo)
        {
            yield return "\"${PLASMABUILD_DEBUG_INFO_LINK_OPTIONS}\"";
        }
    }

    // CMake's own configuration flags (NDEBUG, /RTC1, /Ob1) do not exist in PlasmaBuild builds; targets get the
    // optimisation and debug information options of their configuration instead.
    private static void EmitConfigurationFlags(StringBuilder sb)
    {
        var configurations = string.Join(' ', Enum.GetNames<BuildConfiguration>().Select(name => name.ToUpperInvariant()));
        sb.AppendLine($"foreach(plasmabuild_config IN ITEMS {configurations})");
        sb.AppendLine("    foreach(plasmabuild_language IN ITEMS C CXX)");
        sb.AppendLine("        set(CMAKE_${plasmabuild_language}_FLAGS_${plasmabuild_config} \"\")");
        sb.AppendLine("    endforeach()");
        sb.AppendLine("    foreach(plasmabuild_kind IN ITEMS EXE SHARED MODULE)");
        sb.AppendLine("        set(CMAKE_${plasmabuild_kind}_LINKER_FLAGS_${plasmabuild_config} \"\")");
        sb.AppendLine("    endforeach()");
        sb.AppendLine("endforeach()");
        sb.AppendLine("if(MSVC)");
        sb.AppendLine("    set(PLASMABUILD_UNOPTIMIZED_OPTIONS /Od)");
        sb.AppendLine("    set(PLASMABUILD_OPTIMIZED_OPTIONS /O2)");
        sb.AppendLine("    set(PLASMABUILD_DEBUG_INFO_COMPILE_OPTIONS /Zi)");
        sb.AppendLine("    set(PLASMABUILD_DEBUG_INFO_LINK_OPTIONS /DEBUG)");
        sb.AppendLine("else()");
        sb.AppendLine("    set(PLASMABUILD_UNOPTIMIZED_OPTIONS -O0)");
        sb.AppendLine("    set(PLASMABUILD_OPTIMIZED_OPTIONS -O3)");
        sb.AppendLine("    set(PLASMABUILD_DEBUG_INFO_COMPILE_OPTIONS -g)");
        sb.AppendLine("    set(PLASMABUILD_DEBUG_INFO_LINK_OPTIONS -g)");
        sb.AppendLine("endif()");
        sb.AppendLine();
    }

    private static void EmitConfigurationSetup(StringBuilder sb)
    {
        var configurations = string.Join(';', Enum.GetNames<BuildConfiguration>());
        sb.AppendLine("get_property(PLASMABUILD_MULTI_CONFIG GLOBAL PROPERTY GENERATOR_IS_MULTI_CONFIG)");
        sb.AppendLine("if(PLASMABUILD_MULTI_CONFIG)");
        sb.AppendLine($"    set(CMAKE_CONFIGURATION_TYPES \"{configurations}\" CACHE STRING \"PlasmaBuild configurations\" FORCE)");
        sb.AppendLine("else()");
        sb.AppendLine("    if(NOT CMAKE_BUILD_TYPE)");
        sb.AppendLine("        set(CMAKE_BUILD_TYPE \"Development\" CACHE STRING \"PlasmaBuild configuration\" FORCE)");
        sb.AppendLine("    endif()");
        sb.AppendLine($"    set_property(CACHE CMAKE_BUILD_TYPE PROPERTY STRINGS {configurations.Replace(';', ' ')})");
        sb.AppendLine("endif()");
        sb.AppendLine();
    }

    private void EmitTargetProperties(
        StringBuilder sb,
        BuildContext context,
        TargetRules target,
        string targetName)
    {
        var outputName = target.OutputName ?? target.Name;
        var outputDirectory = target.OutputDirectory ?? context.OutputDirectory;
        var formattedOutputDirectory = FormatAbsolutePath(outputDirectory);

        sb.AppendLine($"set_target_properties({targetName} PROPERTIES");
        sb.AppendLine($"    OUTPUT_NAME {Quote(outputName)}");
        sb.AppendLine($"    RUNTIME_OUTPUT_DIRECTORY {formattedOutputDirectory}");
        sb.AppendLine($"    LIBRARY_OUTPUT_DIRECTORY {formattedOutputDirectory}");
        sb.AppendLine($"    ARCHIVE_OUTPUT_DIRECTORY {formattedOutputDirectory}");
        if (target.Type == TargetType.SharedLibrary)
        {
            sb.AppendLine("    WINDOWS_EXPORT_ALL_SYMBOLS ON");
        }
        if (target.EnableLTO)
        {
            sb.AppendLine("    INTERPROCEDURAL_OPTIMIZATION ON");
        }
        sb.AppendLine(")");

        foreach (var configuration in Enum.GetNames<BuildConfiguration>())
        {
            var propertySuffix = configuration.ToUpperInvariant();
            var configurationOutputDirectory = target.OutputDirectory ??
                                               GetConfigurationOutputDirectory(context, configuration);
            var formattedConfigurationOutputDirectory = FormatAbsolutePath(configurationOutputDirectory);
            sb.AppendLine($"set_property(TARGET {targetName} PROPERTY RUNTIME_OUTPUT_DIRECTORY_{propertySuffix} {formattedConfigurationOutputDirectory})");
            sb.AppendLine($"set_property(TARGET {targetName} PROPERTY LIBRARY_OUTPUT_DIRECTORY_{propertySuffix} {formattedConfigurationOutputDirectory})");
            sb.AppendLine($"set_property(TARGET {targetName} PROPERTY ARCHIVE_OUTPUT_DIRECTORY_{propertySuffix} {formattedConfigurationOutputDirectory})");
        }
    }

    private static string GetConfigurationOutputDirectory(BuildContext context, string configuration)
    {
        var outputRoot = context.OutputDirectory;
        var contextDirectoryName = BuildFolders.GetFolderName(context.Platform, context.Architecture, context.Configuration);
        if (Path.GetFileName(Path.TrimEndingDirectorySeparator(outputRoot))
            .Equals(contextDirectoryName, StringComparison.OrdinalIgnoreCase))
        {
            outputRoot = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(outputRoot)) ?? outputRoot;
        }

        return Path.Combine(outputRoot, BuildFolders.GetFolderName(context.Platform, context.Architecture, configuration));
    }

    private void EmitTargetDependencies(
        StringBuilder sb,
        string targetName,
        string visibility,
        TargetRules target,
        ModuleOwnershipResolver.Plan plan,
        IReadOnlyList<TargetRules> allTargets)
    {
        var importTargets = plan.ImportTargets.Select(importTarget => MakeIdentifier(importTarget.Name));
        EmitListCommand(sb, "target_link_libraries", targetName, visibility, importTargets);

        var dependencyTargets = target.TargetDependencies
            .Concat(target.OptionalTargetDependencies)
            .Concat(target.RuntimeTargets)
            .Select(name => FindTarget(allTargets, name))
            .Where(dependency => dependency is { Enabled: true })
            .Select(dependency => MakeIdentifier(dependency!.Name))
            .Where(dependencyName => !dependencyName.Equals(targetName, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (dependencyTargets.Count > 0 && visibility != "INTERFACE")
        {
            sb.AppendLine($"add_dependencies({targetName}");
            foreach (var dependencyTarget in dependencyTargets)
            {
                sb.AppendLine($"    {dependencyTarget}");
            }
            sb.AppendLine(")");
        }
    }

    private void EmitBuildSteps(
        StringBuilder sb,
        string targetName,
        string phase,
        IReadOnlyList<BuildStep> steps)
    {
        foreach (var step in steps)
        {
            if (step.ManagedAction != null || step.Command.StartsWith("managed:", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine($"# Managed PlasmaBuild step not representable in CMake: {EscapeComment(step.Description)}");
                continue;
            }

            var workingDirectory = string.IsNullOrWhiteSpace(step.WorkingDirectory)
                ? _projectRoot
                : Path.IsPathRooted(step.WorkingDirectory)
                    ? step.WorkingDirectory
                    : Path.Combine(_projectRoot, step.WorkingDirectory);
            var environment = step.Environment.Select(pair => Quote($"{pair.Key}={pair.Value}")).ToList();

            sb.AppendLine("if(WIN32)");
            EmitShellBuildStep(
                sb,
                targetName,
                phase,
                environment,
                "cmd.exe /D /S /C",
                step,
                workingDirectory);
            sb.AppendLine("else()");
            EmitShellBuildStep(
                sb,
                targetName,
                phase,
                environment,
                "/bin/sh -c",
                step,
                workingDirectory);
            sb.AppendLine("endif()");
        }
    }

    private void EmitShellBuildStep(
        StringBuilder sb,
        string targetName,
        string phase,
        IReadOnlyList<string> environment,
        string shell,
        BuildStep step,
        string workingDirectory)
    {
        sb.AppendLine($"    add_custom_command(TARGET {targetName} {phase}");
        sb.AppendLine("        COMMAND ${CMAKE_COMMAND} -E env");
        foreach (var variable in environment)
        {
            sb.AppendLine($"            {variable}");
        }
        sb.AppendLine($"            -- {shell} {Quote(step.Command)}");
        sb.AppendLine($"        WORKING_DIRECTORY {FormatAbsolutePath(workingDirectory)}");
        sb.AppendLine($"        COMMENT {Quote(step.Description)}");
        sb.AppendLine("        VERBATIM");
        sb.AppendLine("    )");
    }

    private static void EmitFrameworkOptions(
        StringBuilder sb,
        string targetName,
        string visibility,
        IEnumerable<string> frameworks)
    {
        var options = frameworks
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(framework => Quote($"SHELL:-framework {framework}"))
            .ToList();
        if (options.Count == 0)
        {
            return;
        }

        sb.AppendLine("if(APPLE)");
        EmitListCommand(sb, "target_link_options", targetName, visibility, options, indent: "    ");
        sb.AppendLine("endif()");
    }

    private static void EmitListCommand(
        StringBuilder sb,
        string command,
        string targetName,
        string visibility,
        IEnumerable<string> values,
        string indent = "")
    {
        var items = values.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct().ToList();
        if (items.Count == 0)
        {
            return;
        }

        sb.AppendLine($"{indent}{command}({targetName} {visibility}");
        foreach (var item in items)
        {
            sb.AppendLine($"{indent}    {item}");
        }
        sb.AppendLine($"{indent})");
    }

    private string GetModuleSourceDirectory(ModuleRules module)
    {
        var sourceDirectory = module.SourceDirectory ?? $"Source/{module.Name}";
        return Path.GetFullPath(Path.IsPathRooted(sourceDirectory)
            ? sourceDirectory
            : Path.Combine(_projectRoot, sourceDirectory));
    }

    private string ResolveModulePath(ModuleRules module, string path)
    {
        return Path.GetFullPath(Path.IsPathRooted(path)
            ? path
            : Path.Combine(GetModuleSourceDirectory(module), path));
    }

    private string FormatLinkItem(string item)
    {
        if (Path.IsPathRooted(item))
        {
            return FormatAbsolutePath(item);
        }

        if (item.Contains('/') || item.Contains('\\'))
        {
            return FormatAbsolutePath(Path.Combine(_projectRoot, item));
        }

        return Quote(item);
    }

    private string FormatAbsolutePath(string path)
    {
        return Quote(FormatAbsolutePathValue(path));
    }

    private string FormatAbsolutePathValue(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var relativePath = Path.GetRelativePath(_projectRoot, fullPath);
        var isWithinProject = relativePath != ".." &&
                              !relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                              !Path.IsPathRooted(relativePath);
        if (isWithinProject)
        {
            return $"${{CMAKE_CURRENT_SOURCE_DIR}}/{NormalizePath(relativePath)}";
        }

        return NormalizePath(fullPath);
    }

    private static string Quote(string value)
    {
        var escaped = NormalizePath(value)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }

    private static string NormalizePath(string value) => value.Replace('\\', '/');

    private static string MakeIdentifier(string value)
    {
        var sb = new StringBuilder(value.Length + 1);
        foreach (var character in value)
        {
            sb.Append(char.IsLetterOrDigit(character) || character is '_' or '.' or '+' or '-'
                ? character
                : '_');
        }

        if (sb.Length == 0 || char.IsDigit(sb[0]))
        {
            sb.Insert(0, "pb_");
        }

        return sb.ToString();
    }

    private static TargetRules? FindTarget(IReadOnlyList<TargetRules> targets, string targetName)
    {
        return targets.FirstOrDefault(target =>
            target.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
            $"{target.Name}Target".Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
            target.GetType().Name.Equals(targetName, StringComparison.OrdinalIgnoreCase));
    }

    private static int GetCStandard(CStandard standard) => standard switch
    {
        CStandard.C11 => 11,
        CStandard.C17 => 17,
        CStandard.C23 or CStandard.Latest => 23,
        _ => 17
    };

    private static int GetCppStandard(CppStandard standard) => standard switch
    {
        CppStandard.Cpp14 => 14,
        CppStandard.Cpp17 => 17,
        CppStandard.Cpp20 => 20,
        CppStandard.Cpp23 or CppStandard.Latest => 23,
        _ => 20
    };

    private static string ToCMakeBoolean(bool value) => value ? "ON" : "OFF";

    private static string EscapeComment(string value) =>
        value.Replace('\r', ' ').Replace('\n', ' ');
}
