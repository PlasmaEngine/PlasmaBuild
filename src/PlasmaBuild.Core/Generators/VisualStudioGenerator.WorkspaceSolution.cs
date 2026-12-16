// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Generators;

// Workspace generation: one makefile project with every module for IntelliSense, plus a launcher project per
// target and platform that builds, deploys and debugs through PlasmaBuild.
public sealed partial class VisualStudioGenerator
{
    private sealed record WorkspacePlatformVariant(TargetPlatform Platform, TargetArchitecture Architecture, string VisualStudioPlatform);
    private sealed record WorkspaceVariantRules(
        IReadOnlyList<TargetRules> Targets,
        IReadOnlyDictionary<string, ModuleRules> Modules);
    private sealed record WorkspaceActionProjectInfo(
        string DisplayName,
        string Path,
        Guid Guid,
        TargetRules Target,
        WorkspacePlatformVariant Platform,
        bool IsAndroidApplication);

    // Workspace projects are NMake launchers. Keep their project-system
    // platform on the universally available host platform and pass the real
    // target platform/architecture to PlasmaBuild on the command line.
    private const string WorkspaceProjectPlatform = "x64";

    private readonly Dictionary<
        (BuildConfiguration Configuration, TargetPlatform Platform, TargetArchitecture Architecture),
        WorkspaceVariantRules> _workspaceRulesByVariant = new();

    /// <summary>
    /// Generates a Visual Studio solution for a multi-target workspace.
    /// </summary>
    public async Task GenerateAsync(
        CompiledRules compiledRules,
        BuildContext baseContext,
        WorkspaceRules workspace,
        IReadOnlyList<TargetRules> targets,
        IReadOnlyList<ModuleRules> modules,
        IReadOnlyDictionary<string, IReadOnlyList<ModuleRules>> modulesByTargetName,
        CancellationToken ct = default)
    {
        if (targets.Count == 0)
        {
            throw new InvalidOperationException($"Workspace '{workspace.Name}' does not contain any targets.");
        }

        var solutionName = workspace.Name;
        var useSlnx = _version == VisualStudioVersion.VS2026;
        var solutionExtension = useSlnx ? "slnx" : "sln";
        var solutionPath = Path.Combine(_projectRoot, $"{solutionName}.{solutionExtension}");
        var projectsDir = Path.Combine(_projectRoot, "Intermediate", "ProjectFiles");
        var workspaceProjectDir = Path.Combine(projectsDir, workspace.Name);
        var workspaceProjectPath = Path.Combine(workspaceProjectDir, $"{workspace.Name}.vcxproj");

        Directory.CreateDirectory(workspaceProjectDir);

        _moduleDict = modules.ToDictionary(m => m.Name);

        var ruleFiles = CollectWorkspaceRuleFiles(compiledRules, modules);

        await GenerateWorkspaceVcxprojAsync(compiledRules, workspace, workspaceProjectPath, targets, modules, modulesByTargetName, ruleFiles, ct);
        await GenerateWorkspaceVcxprojFiltersAsync(workspaceProjectPath + ".filters", modules, ruleFiles, ct);
        await GenerateWorkspaceVcxprojUserAsync(compiledRules, workspaceProjectPath + ".user", targets, ct);
        var actionProjects = await GenerateWorkspaceActionProjectsAsync(
            compiledRules,
            workspace.Name,
            projectsDir,
            targets,
            ct);

        if (useSlnx)
        {
            await GenerateWorkspaceSlnxAsync(solutionPath, workspace.Name, workspaceProjectPath, targets, actionProjects, ct);
        }
        else
        {
            await GenerateWorkspaceSolutionAsync(solutionPath, workspace.Name, workspaceProjectPath, targets, actionProjects, ct);
        }
    }

    private async Task<IReadOnlyList<WorkspaceActionProjectInfo>> GenerateWorkspaceActionProjectsAsync(
        CompiledRules compiledRules,
        string workspaceName,
        string projectsDir,
        IReadOnlyList<TargetRules> targets,
        CancellationToken ct)
    {
        var projects = new List<WorkspaceActionProjectInfo>();

        foreach (var target in targets)
        {
            foreach (var platform in GetWorkspacePlatformVariants(target))
            {
                var variantTarget = CreateWorkspaceTargetForVariant(
                    compiledRules,
                    target,
                    BuildConfiguration.Development,
                    platform);
                var isAndroidApplication = platform.Platform == TargetPlatform.Android &&
                    variantTarget.PostBuildSteps
                        .SelectMany(step => step.Outputs)
                        .Any(output => output.EndsWith(".apk", StringComparison.OrdinalIgnoreCase));
                var buildProject = CreateWorkspaceActionProjectInfo(
                    workspaceName,
                    projectsDir,
                    target,
                    platform,
                    isAndroidApplication);
                await GenerateWorkspaceActionVcxprojAsync(compiledRules, buildProject, ct);
                await GenerateWorkspaceActionVcxprojUserAsync(compiledRules, buildProject, ct);
                projects.Add(buildProject);
            }
        }

        _workspaceRulesByVariant.Clear();

        return projects;
    }

    private WorkspaceActionProjectInfo CreateWorkspaceActionProjectInfo(
        string workspaceName,
        string projectsDir,
        TargetRules target,
        WorkspacePlatformVariant platform,
        bool isAndroidApplication)
    {
        const string action = "Build";
        var displayName = $"{target.Name} {platform.VisualStudioPlatform} {action}";
        var directoryName = SanitizeProjectDirectoryName(displayName);
        var projectDir = Path.Combine(projectsDir, directoryName);
        var projectPath = Path.Combine(projectDir, $"{directoryName}.vcxproj");
        var guid = GenerateGuid($"WorkspaceAction:{workspaceName}:{target.Name}:{platform.VisualStudioPlatform}:{action}");

        return new WorkspaceActionProjectInfo(
            displayName,
            projectPath,
            guid,
            target,
            platform,
            isAndroidApplication);
    }

    private async Task GenerateWorkspaceActionVcxprojAsync(
        CompiledRules compiledRules,
        WorkspaceActionProjectInfo project,
        CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(project.Path)!);

        var toolsVersion = _version switch
        {
            VisualStudioVersion.VS2019 => "16.0",
            VisualStudioVersion.VS2022 => "17.0",
            VisualStudioVersion.VS2026 => "18.0",
            _ => "17.0"
        };
        var projectPlatform = GetWorkspaceActionProjectPlatform(project);
        var sb = new StringBuilder();

        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine($"<Project DefaultTargets=\"Build\" ToolsVersion=\"{toolsVersion}\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");
        sb.AppendLine("  <ItemGroup Label=\"ProjectConfigurations\">");
        foreach (var config in GeneratorConfigurations)
        {
            sb.AppendLine($"    <ProjectConfiguration Include=\"{config}|{projectPlatform}\">");
            sb.AppendLine($"      <Configuration>{config}</Configuration>");
            sb.AppendLine($"      <Platform>{projectPlatform}</Platform>");
            sb.AppendLine("    </ProjectConfiguration>");
        }
        sb.AppendLine("  </ItemGroup>");
        sb.AppendLine("  <PropertyGroup Label=\"Globals\">");
        sb.AppendLine($"    <VCProjectVersion>{toolsVersion}</VCProjectVersion>");
        sb.AppendLine($"    <ProjectGuid>{{{project.Guid}}}</ProjectGuid>");
        sb.AppendLine($"    <RootNamespace>{EscapeXmlAttribute(project.DisplayName.Replace(" ", string.Empty))}</RootNamespace>");
        sb.AppendLine("    <WindowsTargetPlatformVersion>10.0</WindowsTargetPlatformVersion>");
        sb.AppendLine("    <DisableFastUpToDateCheck>true</DisableFastUpToDateCheck>");
        sb.AppendLine("    <PlasmaBuildIntegrationVersion>1</PlasmaBuildIntegrationVersion>");
        sb.AppendLine("    <PlasmaBuildProjectRole>Launcher</PlasmaBuildProjectRole>");
        sb.AppendLine($"    <PlasmaBuildTarget>{EscapeXmlAttribute(project.Target.Name)}</PlasmaBuildTarget>");
        sb.AppendLine($"    <PlasmaBuildTargetPlatform>{project.Platform.Platform}</PlasmaBuildTargetPlatform>");
        sb.AppendLine($"    <PlasmaBuildTargetArchitecture>{project.Platform.Architecture}</PlasmaBuildTargetArchitecture>");
        sb.AppendLine($"    <PlasmaBuildSolutionPlatform>{EscapeXmlAttribute(project.Platform.VisualStudioPlatform)}</PlasmaBuildSolutionPlatform>");
        sb.AppendLine($"    <PlasmaBuildDeployWithVisualStudio>{(UsesVisualStudioDeploy(project) ? "true" : "false")}</PlasmaBuildDeployWithVisualStudio>");
        if (project.Platform.Platform == TargetPlatform.Android)
        {
            sb.AppendLine("    <Keyword>Android</Keyword>");
            sb.AppendLine("    <MinimumVisualStudioVersion>14.0</MinimumVisualStudioVersion>");
            sb.AppendLine("    <ApplicationType>Android</ApplicationType>");
            sb.AppendLine("    <ApplicationTypeRevision>3.0</ApplicationTypeRevision>");
        }
        sb.AppendLine("  </PropertyGroup>");
        AppendPlasmaBuildCommandProperties(sb);
        sb.AppendLine("  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.Default.props\" />");

        foreach (var config in GeneratorConfigurations)
        {
            sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{config}|{projectPlatform}'\" Label=\"Configuration\">");
            sb.AppendLine("    <ConfigurationType>Makefile</ConfigurationType>");
            sb.AppendLine($"    <UseDebugLibraries>{(config == BuildConfiguration.Debug ? "true" : "false")}</UseDebugLibraries>");
            sb.AppendLine("  </PropertyGroup>");
        }

        sb.AppendLine("  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.props\" />");
        sb.AppendLine("  <ImportGroup Label=\"ExtensionSettings\" />");

        foreach (var config in GeneratorConfigurations)
        {
            var buildArguments = GetWorkspaceBuildArguments(project.Target, config, project.Platform, includeDiagnosticsFormat: true);
            var cleanArguments = GetWorkspaceCleanArguments(project.Target, config, project.Platform);
            var outputPath = project.IsAndroidApplication
                ? GetWorkspaceDeployOutputPath(project.Target, config, project.Platform.Platform, project.Platform.Architecture)
                : GetWorkspaceTargetOutputPath(project.Target, config, project.Platform.Platform, project.Platform.Architecture);
            var outputReference = project.IsAndroidApplication
                ? EscapeXmlAttribute($"$(SolutionDir){outputPath}")
                : GetWorkspaceTargetOutputReference(
                    CreateWorkspaceTargetForVariant(compiledRules, project.Target, config, project.Platform),
                    config,
                    project.Platform.Platform,
                    project.Platform.Architecture);

            sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{config}|{projectPlatform}'\">");
            sb.AppendLine($"    <NMakeBuildCommandLine>{BuildWorkspacePlasmaBuildCommand(buildArguments)}</NMakeBuildCommandLine>");
            sb.AppendLine($"    <NMakeReBuildCommandLine>{BuildWorkspacePlasmaBuildCommand(cleanArguments, buildArguments)}</NMakeReBuildCommandLine>");
            sb.AppendLine($"    <NMakeCleanCommandLine>{BuildWorkspacePlasmaBuildCommand(cleanArguments)}</NMakeCleanCommandLine>");
            sb.AppendLine($"    <NMakeOutput>{outputReference}</NMakeOutput>");
            sb.AppendLine($"    <PlasmaBuildOutput>{outputReference}</PlasmaBuildOutput>");
            if (project.IsAndroidApplication)
            {
                var absolutePackagePath = Path.Combine(_projectRoot, outputPath);
                sb.AppendLine($"    <PackagePath>{EscapeXmlAttribute(absolutePackagePath)}</PackagePath>");
                sb.AppendLine("    <DebuggerFlavor>AndroidDebugger</DebuggerFlavor>");
            }
            AppendPlatformProjectProperties(sb, project.Platform.Platform, project.Platform.Architecture, config);
            sb.AppendLine("  </PropertyGroup>");
        }

        sb.AppendLine("  <PropertyGroup Label=\"UserMacros\" />");
        sb.AppendLine("  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.targets\" />");
        sb.AppendLine("</Project>");

        await File.WriteAllTextAsync(project.Path, sb.ToString(), ct);
    }

    private async Task GenerateWorkspaceActionVcxprojUserAsync(
        CompiledRules compiledRules,
        WorkspaceActionProjectInfo project,
        CancellationToken ct)
    {
        var isWindowsExecutable = project.Platform.Platform == TargetPlatform.Windows &&
            project.Target.Type == TargetType.Executable;
        var runsThroughPlasmaBuild = RunsThroughPlasmaBuild(project);
        var userPath = project.Path + ".user";
        if (!project.IsAndroidApplication && !isWindowsExecutable && !runsThroughPlasmaBuild)
        {
            if (File.Exists(userPath))
            {
                File.Delete(userPath);
            }
            return;
        }

        var toolsVersion = _version switch
        {
            VisualStudioVersion.VS2019 => "16.0",
            VisualStudioVersion.VS2022 => "17.0",
            VisualStudioVersion.VS2026 => "18.0",
            _ => "17.0"
        };
        var projectPlatform = GetWorkspaceActionProjectPlatform(project);
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine($"<Project ToolsVersion=\"{toolsVersion}\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");
        foreach (var config in GeneratorConfigurations)
        {
            sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{config}|{projectPlatform}'\">");
            if (project.IsAndroidApplication)
            {
                var packagePath = GetWorkspaceDeployOutputPath(project.Target, config, project.Platform.Platform, project.Platform.Architecture);
                var absolutePackagePath = Path.Combine(_projectRoot, packagePath);
                sb.AppendLine("    <DebuggerFlavor>AndroidDebugger</DebuggerFlavor>");
                sb.AppendLine("    <DebuggerType>NativeOnly</DebuggerType>");
                sb.AppendLine($"    <PackagePath>{EscapeXmlAttribute(absolutePackagePath)}</PackagePath>");
            }
            else if (runsThroughPlasmaBuild)
            {
                // No vendor debugger integration: F5 deploys and runs on the device through the platform
                // plugin, with the device output in a console window.
                var runArguments = $"run {project.Target.Name} -c {config} --platform {project.Platform.Platform} --arch {project.Platform.Architecture}";
                sb.AppendLine("    <LocalDebuggerCommand>$(ComSpec)</LocalDebuggerCommand>");
                sb.AppendLine($"    <LocalDebuggerCommandArguments>/s /c \"{EscapeXmlAttribute(_plasmaBuildCommand)} {EscapeXmlAttribute(runArguments)}\"</LocalDebuggerCommandArguments>");
                sb.AppendLine($"    <LocalDebuggerWorkingDirectory>{EscapeXmlAttribute(_projectRoot)}</LocalDebuggerWorkingDirectory>");
                sb.AppendLine("    <DebuggerFlavor>WindowsLocalDebugger</DebuggerFlavor>");
            }
            else
            {
                var outputReference = GetWorkspaceTargetOutputReference(
                    CreateWorkspaceTargetForVariant(compiledRules, project.Target, config, project.Platform),
                    config,
                    project.Platform.Platform,
                    project.Platform.Architecture);
                sb.AppendLine($"    <LocalDebuggerCommand>{outputReference}</LocalDebuggerCommand>");
                sb.AppendLine("    <LocalDebuggerWorkingDirectory>$(SolutionDir)</LocalDebuggerWorkingDirectory>");
                sb.AppendLine("    <DebuggerFlavor>WindowsLocalDebugger</DebuggerFlavor>");
            }
            sb.AppendLine("  </PropertyGroup>");
        }
        sb.AppendLine("</Project>");

        await File.WriteAllTextAsync(userPath, sb.ToString(), ct);
    }

    private async Task GenerateWorkspaceVcxprojAsync(
        CompiledRules compiledRules,
        WorkspaceRules workspace,
        string projectPath,
        IReadOnlyList<TargetRules> targets,
        IReadOnlyList<ModuleRules> modules,
        IReadOnlyDictionary<string, IReadOnlyList<ModuleRules>> modulesByTargetName,
        IReadOnlyList<string> ruleFiles,
        CancellationToken ct)
    {
        var projectGuid = GenerateGuid($"Workspace:{workspace.Name}");
        var sourceFiles = CollectWorkspaceFiles(modules, ["*.cpp", "*.c"]);
        var headerFiles = CollectWorkspaceFiles(modules, ["*.h", "*.hpp"]);
        var projectDirectory = Path.GetDirectoryName(projectPath)!;

        var toolsVersion = _version switch
        {
            VisualStudioVersion.VS2019 => "16.0",
            VisualStudioVersion.VS2022 => "17.0",
            VisualStudioVersion.VS2026 => "18.0",
            _ => "17.0"
        };

        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine($"<Project DefaultTargets=\"Build\" ToolsVersion=\"{toolsVersion}\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");

        sb.AppendLine("  <ItemGroup Label=\"ProjectConfigurations\">");
        foreach (var target in targets)
        {
            foreach (var config in GeneratorConfigurations)
            {
                foreach (var platform in GetWorkspacePlatformVariants(target))
                {
                    var projectConfigurationName = GetWorkspaceProjectConfigurationName(target, config, platform);
                    sb.AppendLine($"    <ProjectConfiguration Include=\"{projectConfigurationName}|{WorkspaceProjectPlatform}\">");
                    sb.AppendLine($"      <Configuration>{projectConfigurationName}</Configuration>");
                    sb.AppendLine($"      <Platform>{WorkspaceProjectPlatform}</Platform>");
                    sb.AppendLine("    </ProjectConfiguration>");
                }
            }
        }
        sb.AppendLine("  </ItemGroup>");

        sb.AppendLine("  <PropertyGroup Label=\"Globals\">");
        sb.AppendLine($"    <VCProjectVersion>{toolsVersion}</VCProjectVersion>");
        sb.AppendLine($"    <ProjectGuid>{{{projectGuid}}}</ProjectGuid>");
        sb.AppendLine($"    <RootNamespace>{EscapeXmlAttribute(workspace.Name)}</RootNamespace>");
        sb.AppendLine("    <WindowsTargetPlatformVersion>10.0</WindowsTargetPlatformVersion>");
        sb.AppendLine("  </PropertyGroup>");
        AppendPlasmaBuildCommandProperties(sb);

        sb.AppendLine("  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.Default.props\" />");

        foreach (var target in targets)
        {
            foreach (var config in GeneratorConfigurations)
            {
                foreach (var platform in GetWorkspacePlatformVariants(target))
                {
                    var projectConfigurationName = GetWorkspaceProjectConfigurationName(target, config, platform);
                    sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{projectConfigurationName}|{WorkspaceProjectPlatform}'\" Label=\"Configuration\">");
                    sb.AppendLine("    <ConfigurationType>Makefile</ConfigurationType>");
                    sb.AppendLine("  </PropertyGroup>");
                }
            }
        }

        sb.AppendLine("  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.props\" />");
        sb.AppendLine("  <ImportGroup Label=\"ExtensionSettings\" />");

        foreach (var target in targets)
        {
            foreach (var config in GeneratorConfigurations)
            {
                foreach (var platform in GetWorkspacePlatformVariants(target))
                {
                    var projectConfigurationName = GetWorkspaceProjectConfigurationName(target, config, platform);
                    var (configTarget, targetModules, variantContext) = CreateWorkspaceRulesForVariant(
                        compiledRules,
                        target,
                        config,
                        platform,
                        modulesByTargetName.TryGetValue(target.Name, out var resolvedModules)
                            ? resolvedModules
                            : modules);
                    var outputReference = GetWorkspaceTargetOutputReference(configTarget, config, platform.Platform, platform.Architecture);
                    var includePaths = BuildWorkspaceIncludePaths(targetModules);
                    var definitions = BuildWorkspaceDefinitions(targetModules, configTarget, variantContext);

                    var buildArguments = GetWorkspaceBuildArguments(target, config, platform, includeDiagnosticsFormat: true);
                    var cleanArguments = GetWorkspaceCleanArguments(target, config, platform);

                    sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{projectConfigurationName}|{WorkspaceProjectPlatform}'\">");
                    sb.AppendLine($"    <NMakeBuildCommandLine>{BuildWorkspacePlasmaBuildCommand(buildArguments)}</NMakeBuildCommandLine>");
                    sb.AppendLine($"    <NMakeReBuildCommandLine>{BuildWorkspacePlasmaBuildCommand(cleanArguments, buildArguments)}</NMakeReBuildCommandLine>");
                    sb.AppendLine($"    <NMakeCleanCommandLine>{BuildWorkspacePlasmaBuildCommand(cleanArguments)}</NMakeCleanCommandLine>");
                    sb.AppendLine($"    <NMakeOutput>{outputReference}</NMakeOutput>");
                    sb.AppendLine($"    <NMakeIncludeSearchPath>{EscapeXmlAttribute(string.Join(';', includePaths))}</NMakeIncludeSearchPath>");
                    sb.AppendLine($"    <NMakePreprocessorDefinitions>{EscapeXmlAttribute(string.Join(';', definitions))};$(NMakePreprocessorDefinitions)</NMakePreprocessorDefinitions>");
                    sb.AppendLine("  </PropertyGroup>");
                }
            }
        }

        sb.AppendLine("  <PropertyGroup Label=\"UserMacros\" />");

        sb.AppendLine("  <ItemGroup>");
        foreach (var source in sourceFiles)
        {
            var relativePath = Path.GetRelativePath(projectDirectory, source);
            sb.AppendLine($"    <ClCompile Include=\"{EscapeXmlAttribute(relativePath)}\" />");
        }
        sb.AppendLine("  </ItemGroup>");

        sb.AppendLine("  <ItemGroup>");
        foreach (var header in headerFiles)
        {
            var relativePath = Path.GetRelativePath(projectDirectory, header);
            sb.AppendLine($"    <ClInclude Include=\"{EscapeXmlAttribute(relativePath)}\" />");
        }
        sb.AppendLine("  </ItemGroup>");

        if (ruleFiles.Count > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var ruleFile in ruleFiles)
            {
                var relativePath = Path.GetRelativePath(projectDirectory, ruleFile);
                sb.AppendLine($"    <None Include=\"{EscapeXmlAttribute(relativePath)}\" />");
            }
            sb.AppendLine("  </ItemGroup>");
        }

        sb.AppendLine("  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.targets\" />");
        sb.AppendLine("</Project>");

        await File.WriteAllTextAsync(projectPath, sb.ToString(), ct);
    }

    private (TargetRules Target, IReadOnlyList<ModuleRules> Modules, BuildContext Context) CreateWorkspaceRulesForVariant(
        CompiledRules compiledRules,
        TargetRules target,
        BuildConfiguration config,
        WorkspacePlatformVariant platform,
        IReadOnlyList<ModuleRules> fallbackModules)
    {
        var context = CreateWorkspaceVariantContext(config, platform);
        var variantRules = GetWorkspaceVariantRules(compiledRules, context);
        var configTarget = FindWorkspaceTargetVariant(variantRules.Targets, target) ?? target;
        var variantModules = fallbackModules
            .Select(module => variantRules.Modules.TryGetValue(module.Name, out var configModule) ? configModule : module)
            .ToList();

        return (configTarget, variantModules, context);
    }

    private TargetRules CreateWorkspaceTargetForVariant(
        CompiledRules compiledRules,
        TargetRules target,
        BuildConfiguration config,
        WorkspacePlatformVariant platform)
    {
        var variantRules = GetWorkspaceVariantRules(compiledRules, CreateWorkspaceVariantContext(config, platform));
        return FindWorkspaceTargetVariant(variantRules.Targets, target) ?? target;
    }

    private BuildContext CreateWorkspaceVariantContext(BuildConfiguration config, WorkspacePlatformVariant platform) => new()
    {
        Platform = platform.Platform,
        Architecture = platform.Architecture,
        Configuration = config,
        ProjectRoot = _projectRoot,
        IntermediateDirectory = Path.Combine(_projectRoot, "Intermediate", BuildFolders.GetFolderName(platform.Platform, platform.Architecture, config)),
        OutputDirectory = Path.Combine(_projectRoot, "Binaries", BuildFolders.GetFolderName(platform.Platform, platform.Architecture, config))
    };

    private WorkspaceVariantRules GetWorkspaceVariantRules(
        CompiledRules compiledRules,
        BuildContext context)
    {
        var key = (context.Configuration, context.Platform, context.Architecture);
        if (_workspaceRulesByVariant.TryGetValue(key, out var cachedRules))
        {
            return cachedRules;
        }

        var rules = new WorkspaceVariantRules(
            compiledRules.CreateTargetRules(context),
            compiledRules.CreateModuleRules(context)
                .GroupBy(module => module.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase));
        _workspaceRulesByVariant.Add(key, rules);
        return rules;
    }

    private static TargetRules? FindWorkspaceTargetVariant(
        IReadOnlyList<TargetRules> targets,
        TargetRules target)
    {
        return targets.FirstOrDefault(candidate => candidate.GetType() == target.GetType())
            ?? targets.FirstOrDefault(candidate =>
                candidate.Name.Equals(target.Name, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<WorkspacePlatformVariant> GetWorkspacePlatformVariants(TargetRules target)
    {
        var variants = new List<WorkspacePlatformVariant>();

        if (target.SupportedPlatforms.Contains(TargetPlatform.Windows))
        {
            variants.Add(new WorkspacePlatformVariant(TargetPlatform.Windows, TargetArchitecture.X64, "Windows-x64"));
            variants.Add(new WorkspacePlatformVariant(TargetPlatform.Windows, TargetArchitecture.ARM64, "Windows-ARM64"));
        }

        if (target.SupportedPlatforms.Contains(TargetPlatform.Android))
        {
            variants.Add(new WorkspacePlatformVariant(TargetPlatform.Android, TargetArchitecture.ARM64, "Android-ARM64"));
        }

        if (target.SupportedPlatforms.Contains(TargetPlatform.WebAssembly))
        {
            variants.Add(new WorkspacePlatformVariant(TargetPlatform.WebAssembly, TargetArchitecture.Wasm32, "WebAssembly-Wasm32"));
        }

        // Plugin platforms (for example consoles). Their launcher projects use the vendor's Visual Studio
        // platform when the plugin provides one, so vendor deploy and debugging work, and x64 otherwise.
        foreach (var platform in target.SupportedPlatforms.Distinct())
        {
            var descriptor = PlatformRegistry.Get(platform);
            if (descriptor?.PluginId == null)
            {
                continue;
            }

            var architecture = descriptor.DefaultArchitecture;
            variants.Add(new WorkspacePlatformVariant(platform, architecture, $"{platform}-{architecture}"));
        }

        return variants.Count > 0
            ? variants
            : [new WorkspacePlatformVariant(TargetPlatform.Windows, TargetArchitecture.X64, "Windows-x64")];
    }

    private static IEnumerable<string> GetWorkspacePlatformNames(IReadOnlyList<TargetRules> targets)
    {
        return targets
            .SelectMany(GetWorkspacePlatformVariants)
            .Select(v => v.VisualStudioPlatform)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string GetWorkspaceBuildArguments(
        TargetRules target,
        BuildConfiguration config,
        WorkspacePlatformVariant platform,
        bool includeDiagnosticsFormat)
    {
        var diagnostics = includeDiagnosticsFormat ? " --diagnostics-format visualstudio" : string.Empty;
        return $"build {target.Name} -c {config} --platform {platform.Platform} --arch {platform.Architecture}{diagnostics}";
    }

    private static string GetWorkspaceCleanArguments(
        TargetRules target,
        BuildConfiguration config,
        WorkspacePlatformVariant platform)
    {
        return $"clean {target.Name} -c {config} --platform {platform.Platform}";
    }

    private static string GetWorkspaceDeployOutputPath(
        TargetRules target,
        BuildConfiguration configuration,
        TargetPlatform platform,
        TargetArchitecture architecture)
    {
        return platform == TargetPlatform.Android
            ? $"Binaries\\{BuildFolders.GetFolderName(platform, architecture, configuration)}\\{target.OutputName ?? target.Name}.apk"
            : GetWorkspaceTargetOutputPath(target, configuration, platform, architecture);
    }

    private static string SanitizeProjectDirectoryName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var chars = name.Select(ch => invalidChars.Contains(ch) ? '_' : ch).ToArray();
        return new string(chars).Replace(' ', '_');
    }

    private string BuildWorkspacePlasmaBuildCommand(string arguments)
    {
        return $"cd /d \"{EscapeXmlAttribute(_projectRoot)}\" &amp;&amp; {EscapeXmlAttribute(_plasmaBuildCommand)} {EscapeXmlAttribute(arguments)}";
    }

    /// <summary>
    /// Whether the launcher deploys through Visual Studio: Android packages, and plugin executables whose
    /// platform has a vendor Visual Studio integration (its deploy provider and debugger are used).
    /// </summary>
    private static bool UsesVisualStudioDeploy(WorkspaceActionProjectInfo project)
    {
        if (project.IsAndroidApplication)
        {
            return true;
        }

        var descriptor = PlatformRegistry.Get(project.Platform.Platform);
        return descriptor?.PluginId != null &&
            descriptor.VisualStudioPlatform != null &&
            project.Target.Type == TargetType.Executable;
    }

    /// <summary>
    /// Whether F5 runs the launcher through <c>plasmabuild run</c>: WebAssembly programs (served to the browser),
    /// and plugin executables without a vendor Visual Studio integration whose plugin can deploy.
    /// </summary>
    private static bool RunsThroughPlasmaBuild(WorkspaceActionProjectInfo project)
    {
        if (project.Platform.Platform == TargetPlatform.WebAssembly)
        {
            return project.Target.Type == TargetType.Executable;
        }

        var descriptor = PlatformRegistry.Get(project.Platform.Platform);
        return descriptor?.PluginId != null &&
            descriptor.VisualStudioPlatform == null &&
            project.Target.Type == TargetType.Executable &&
            PlatformRegistry.GetDeployer(project.Platform.Platform) != null;
    }

    private static string GetWorkspaceActionProjectPlatform(WorkspaceActionProjectInfo project)
    {
        if (project.Platform.Platform == TargetPlatform.Android)
        {
            return "ARM64";
        }

        var descriptor = PlatformRegistry.Get(project.Platform.Platform);
        return descriptor?.PluginId != null && descriptor.VisualStudioPlatform != null
            ? descriptor.VisualStudioPlatform
            : WorkspaceProjectPlatform;
    }

    private static void AppendPlatformProjectProperties(
        StringBuilder sb, TargetPlatform platform, TargetArchitecture architecture, BuildConfiguration configuration)
    {
        var descriptor = PlatformRegistry.Get(platform);
        if (descriptor == null)
        {
            return;
        }

        var outputDirectory = $"$(SolutionDir)Binaries\\{BuildFolders.GetFolderName(platform, architecture, configuration)}\\";
        foreach (var (name, value) in descriptor.VisualStudioProperties)
        {
            var expanded = value
                .Replace("{Configuration}", configuration.ToString(), StringComparison.Ordinal)
                .Replace("{OutputDirectory}", outputDirectory, StringComparison.Ordinal);
            sb.AppendLine($"    <{name}>{EscapeXmlAttribute(expanded)}</{name}>");
        }
    }

    private static void AppendPlasmaBuildCommandProperties(StringBuilder sb)
    {
        sb.AppendLine("  <PropertyGroup>");
        sb.AppendLine("    <PlasmaBuildCommand Condition=\"'$(PLASMABUILD_EXECUTABLE)' != ''\">&quot;$(PLASMABUILD_EXECUTABLE)&quot;</PlasmaBuildCommand>");
        sb.AppendLine("    <PlasmaBuildCommand Condition=\"'$(PlasmaBuildCommand)' == '' and '$(PLASMA_BUILD_DIR)' != ''\">&quot;$(PLASMA_BUILD_DIR)\\plasmabuild.exe&quot;</PlasmaBuildCommand>");
        sb.AppendLine("    <PlasmaBuildCommand Condition=\"'$(PlasmaBuildCommand)' == '' and Exists('$(SolutionDir)Data\\Tools\\PlasmaBuild\\plasmabuild.exe')\">&quot;$(SolutionDir)Data\\Tools\\PlasmaBuild\\plasmabuild.exe&quot;</PlasmaBuildCommand>");
        sb.AppendLine("    <PlasmaBuildCommand Condition=\"'$(PlasmaBuildCommand)' == ''\">plasmabuild</PlasmaBuildCommand>");
        sb.AppendLine("  </PropertyGroup>");
    }

    private string BuildWorkspacePlasmaBuildCommand(string firstArguments, string secondArguments)
    {
        var command = EscapeXmlAttribute(_plasmaBuildCommand);
        return $"cd /d \"{EscapeXmlAttribute(_projectRoot)}\" &amp;&amp; {command} {EscapeXmlAttribute(firstArguments)} &amp;&amp; {command} {EscapeXmlAttribute(secondArguments)}";
    }

    private string BuildWorkspacePlasmaBuildCommand(string firstArguments, string secondArguments, string thirdArguments)
    {
        var command = EscapeXmlAttribute(_plasmaBuildCommand);
        return $"cd /d \"{EscapeXmlAttribute(_projectRoot)}\" &amp;&amp; {command} {EscapeXmlAttribute(firstArguments)} &amp;&amp; {command} {EscapeXmlAttribute(secondArguments)} &amp;&amp; {command} {EscapeXmlAttribute(thirdArguments)}";
    }

    private async Task GenerateWorkspaceSolutionAsync(
        string solutionPath,
        string workspaceName,
        string projectPath,
        IReadOnlyList<TargetRules> targets,
        IReadOnlyList<WorkspaceActionProjectInfo> actionProjects,
        CancellationToken ct)
    {
        var sb = new StringBuilder();

        var (formatVersion, vsVersion, minVsVersion) = _version switch
        {
            VisualStudioVersion.VS2019 => ("12.00", "16", "10.0.40219.1"),
            VisualStudioVersion.VS2022 => ("12.00", "17", "10.0.40219.1"),
            VisualStudioVersion.VS2026 => ("12.00", "18", "10.0.40219.1"),
            _ => ("12.00", "17", "10.0.40219.1")
        };

        const string CppProjectTypeGuid = "8BC9CEB8-8B4A-11D0-8D11-00A0C91BC942";
        const string SolutionFolderTypeGuid = "2150E333-8FDC-42A3-9474-1A3956D46DE8";
        var projectGuid = GenerateGuid($"Workspace:{workspaceName}");
        var projectFolderGuid = GenerateGuid($"WorkspaceFolder:{workspaceName}:Project");
        var launcherFolderGuid = GenerateGuid($"WorkspaceFolder:{workspaceName}:Launcher");
        var launcherPlatformFolderGuids = actionProjects
            .Select(actionProject => actionProject.Platform.Platform)
            .Distinct()
            .ToDictionary(
                platform => platform,
                platform => GenerateGuid($"WorkspaceFolder:{workspaceName}:Launcher:{platform}"));
        var relativePath = Path.GetRelativePath(_projectRoot, projectPath);

        sb.AppendLine();
        sb.AppendLine($"Microsoft Visual Studio Solution File, Format Version {formatVersion}");
        sb.AppendLine($"# Visual Studio Version {vsVersion}");
        sb.AppendLine($"VisualStudioVersion = {vsVersion}.0.00000.0");
        sb.AppendLine($"MinimumVisualStudioVersion = {minVsVersion}");
        sb.AppendLine($"Project(\"{{{SolutionFolderTypeGuid}}}\") = \"Project\", \"Project\", \"{{{projectFolderGuid}}}\"");
        sb.AppendLine("EndProject");
        sb.AppendLine($"Project(\"{{{SolutionFolderTypeGuid}}}\") = \"Launcher\", \"Launcher\", \"{{{launcherFolderGuid}}}\"");
        sb.AppendLine("EndProject");
        foreach (var (platform, folderGuid) in launcherPlatformFolderGuids)
        {
            sb.AppendLine($"Project(\"{{{SolutionFolderTypeGuid}}}\") = \"{platform}\", \"{platform}\", \"{{{folderGuid}}}\"");
            sb.AppendLine("EndProject");
        }
        sb.AppendLine($"Project(\"{{{CppProjectTypeGuid}}}\") = \"{workspaceName}\", \"{relativePath}\", \"{{{projectGuid}}}\"");
        sb.AppendLine("EndProject");
        foreach (var actionProject in actionProjects)
        {
            var actionProjectPath = Path.GetRelativePath(_projectRoot, actionProject.Path);
            sb.AppendLine($"Project(\"{{{CppProjectTypeGuid}}}\") = \"{actionProject.DisplayName}\", \"{actionProjectPath}\", \"{{{actionProject.Guid}}}\"");
            sb.AppendLine("EndProject");
        }
        sb.AppendLine("Global");
        sb.AppendLine("\tGlobalSection(SolutionConfigurationPlatforms) = preSolution");
        foreach (var target in targets)
        {
            foreach (var config in GeneratorConfigurations)
            {
                var configurationName = GetWorkspaceConfigurationName(target, config);
                foreach (var platform in GetWorkspacePlatformVariants(target))
                {
                    sb.AppendLine($"\t\t{configurationName}|{platform.VisualStudioPlatform} = {configurationName}|{platform.VisualStudioPlatform}");
                }
            }
        }
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("\tGlobalSection(ProjectConfigurationPlatforms) = postSolution");
        foreach (var target in targets)
        {
            foreach (var config in GeneratorConfigurations)
            {
                var configurationName = GetWorkspaceConfigurationName(target, config);
                foreach (var platform in GetWorkspacePlatformVariants(target))
                {
                    var projectConfigurationName = GetWorkspaceProjectConfigurationName(target, config, platform);
                    sb.AppendLine($"\t\t{{{projectGuid}}}.{configurationName}|{platform.VisualStudioPlatform}.ActiveCfg = {projectConfigurationName}|{WorkspaceProjectPlatform}");
                }
            }
        }
        foreach (var actionProject in actionProjects)
        {
            foreach (var config in GeneratorConfigurations)
            {
                foreach (var solutionTarget in targets)
                {
                    var configurationName = GetWorkspaceConfigurationName(solutionTarget, config);
                    foreach (var platform in GetWorkspacePlatformVariants(solutionTarget))
                    {
                        var projectConfig = config.ToString();
                        var projectPlatform = GetWorkspaceActionProjectPlatform(actionProject);
                        sb.AppendLine($"\t\t{{{actionProject.Guid}}}.{configurationName}|{platform.VisualStudioPlatform}.ActiveCfg = {projectConfig}|{projectPlatform}");

                        if (actionProject.Target.Name.Equals(solutionTarget.Name, StringComparison.OrdinalIgnoreCase) &&
                            actionProject.Platform.VisualStudioPlatform.Equals(platform.VisualStudioPlatform, StringComparison.OrdinalIgnoreCase))
                        {
                            sb.AppendLine($"\t\t{{{actionProject.Guid}}}.{configurationName}|{platform.VisualStudioPlatform}.Build.0 = {projectConfig}|{projectPlatform}");
                            if (UsesVisualStudioDeploy(actionProject))
                            {
                                sb.AppendLine($"\t\t{{{actionProject.Guid}}}.{configurationName}|{platform.VisualStudioPlatform}.Deploy.0 = {projectConfig}|{projectPlatform}");
                            }
                        }
                    }
                }
            }
        }
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("\tGlobalSection(NestedProjects) = preSolution");
        sb.AppendLine($"\t\t{{{projectGuid}}} = {{{projectFolderGuid}}}");
        foreach (var (platform, folderGuid) in launcherPlatformFolderGuids)
        {
            sb.AppendLine($"\t\t{{{folderGuid}}} = {{{launcherFolderGuid}}}");
            foreach (var actionProject in actionProjects.Where(project => project.Platform.Platform == platform))
            {
                sb.AppendLine($"\t\t{{{actionProject.Guid}}} = {{{folderGuid}}}");
            }
        }
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("\tGlobalSection(SolutionProperties) = preSolution");
        sb.AppendLine("\t\tHideSolutionNode = FALSE");
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("\tGlobalSection(ExtensibilityGlobals) = postSolution");
        sb.AppendLine($"\t\tSolutionGuid = {{{GenerateGuid(workspaceName)}}}");
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("EndGlobal");

        await File.WriteAllTextAsync(solutionPath, sb.ToString(), ct);
    }

    private async Task GenerateWorkspaceSlnxAsync(
        string solutionPath,
        string workspaceName,
        string projectPath,
        IReadOnlyList<TargetRules> targets,
        IReadOnlyList<WorkspaceActionProjectInfo> actionProjects,
        CancellationToken ct)
    {
        var relativePath = Path.GetRelativePath(_projectRoot, projectPath).Replace('\\', '/');
        var sb = new StringBuilder();

        sb.AppendLine("<Solution>");
        sb.AppendLine("  <Configurations>");
        foreach (var target in targets)
        {
            foreach (var config in GeneratorConfigurations)
            {
                sb.AppendLine($"    <BuildType Name=\"{EscapeXmlAttribute(GetWorkspaceConfigurationName(target, config))}\" />");
            }
        }
        foreach (var platform in GetWorkspacePlatformNames(targets))
        {
            sb.AppendLine($"    <Platform Name=\"{EscapeXmlAttribute(platform)}\" />");
        }
        sb.AppendLine("  </Configurations>");
        sb.AppendLine("  <Folder Name=\"/Project/\">");
        sb.AppendLine($"    <Project Path=\"{EscapeXmlAttribute(relativePath)}\">");
        foreach (var target in targets)
        {
            foreach (var config in GeneratorConfigurations)
            {
                var solutionConfigurationName = GetWorkspaceConfigurationName(target, config);
                foreach (var platform in GetWorkspacePlatformVariants(target))
                {
                    var solutionConfiguration = $"{solutionConfigurationName}|{platform.VisualStudioPlatform}";
                    var projectConfigurationName = GetWorkspaceProjectConfigurationName(target, config, platform);
                    sb.AppendLine($"      <BuildType Solution=\"{EscapeXmlAttribute(solutionConfiguration)}\" Project=\"{EscapeXmlAttribute(projectConfigurationName)}\" />");
                    sb.AppendLine($"      <Platform Solution=\"{EscapeXmlAttribute(solutionConfiguration)}\" Project=\"{WorkspaceProjectPlatform}\" />");
                }
            }
        }
        sb.AppendLine("      <Build Project=\"false\" />");
        sb.AppendLine("    </Project>");
        sb.AppendLine("  </Folder>");
        sb.AppendLine("  <Folder Name=\"/Launcher/\" />");
        foreach (var platformGroup in actionProjects.GroupBy(actionProject => actionProject.Platform.Platform))
        {
            sb.AppendLine($"  <Folder Name=\"/Launcher/{platformGroup.Key}/\">");
            foreach (var actionProject in platformGroup)
            {
                var actionProjectPath = Path.GetRelativePath(_projectRoot, actionProject.Path).Replace('\\', '/');
                var actionProjectPlatform = GetWorkspaceActionProjectPlatform(actionProject);
                sb.AppendLine($"    <Project Path=\"{EscapeXmlAttribute(actionProjectPath)}\">");
                foreach (var solutionTarget in targets)
                {
                    foreach (var config in GeneratorConfigurations)
                    {
                        var solutionConfigurationName = GetWorkspaceConfigurationName(solutionTarget, config);
                        foreach (var platform in GetWorkspacePlatformVariants(solutionTarget))
                        {
                            var solutionConfiguration = $"{solutionConfigurationName}|{platform.VisualStudioPlatform}";
                            sb.AppendLine($"      <BuildType Solution=\"{EscapeXmlAttribute(solutionConfiguration)}\" Project=\"{config}\" />");
                            sb.AppendLine($"      <Platform Solution=\"{EscapeXmlAttribute(solutionConfiguration)}\" Project=\"{EscapeXmlAttribute(actionProjectPlatform)}\" />");

                            var isActiveConfiguration =
                                actionProject.Target.Name.Equals(solutionTarget.Name, StringComparison.OrdinalIgnoreCase) &&
                                actionProject.Platform.VisualStudioPlatform.Equals(platform.VisualStudioPlatform, StringComparison.OrdinalIgnoreCase);
                            if (!isActiveConfiguration)
                            {
                                sb.AppendLine($"      <Build Solution=\"{EscapeXmlAttribute(solutionConfiguration)}\" Project=\"false\" />");
                            }
                            else if (UsesVisualStudioDeploy(actionProject))
                            {
                                sb.AppendLine($"      <Deploy Solution=\"{EscapeXmlAttribute(solutionConfiguration)}\" />");
                            }
                        }
                    }
                }
                sb.AppendLine("    </Project>");
            }
            sb.AppendLine("  </Folder>");
        }
        sb.AppendLine("</Solution>");

        await File.WriteAllTextAsync(solutionPath, sb.ToString(), ct);
    }

    internal static string GetWorkspaceConfigurationName(TargetRules target, BuildConfiguration configuration)
    {
        return $"{target.Name}-{configuration}";
    }

    private static string GetWorkspaceProjectConfigurationName(
        TargetRules target,
        BuildConfiguration configuration,
        WorkspacePlatformVariant platform)
    {
        return $"{GetWorkspaceConfigurationName(target, configuration)}-{platform.VisualStudioPlatform}";
    }

    private List<string> CollectWorkspaceFiles(IReadOnlyList<ModuleRules> modules, IReadOnlyList<string> patterns)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var module in modules)
        {
            var sourceDir = Path.Combine(_projectRoot, module.SourceDirectory ?? $"Source/{module.Name}");
            if (!Directory.Exists(sourceDir))
            {
                continue;
            }

            foreach (var pattern in patterns)
            {
                foreach (var file in Directory.GetFiles(sourceDir, pattern, SearchOption.AllDirectories))
                {
                    if (seen.Add(file))
                    {
                        files.Add(file);
                    }
                }
            }
        }

        return files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> CollectWorkspaceRuleFiles(CompiledRules compiledRules, IReadOnlyList<ModuleRules> modules)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRuleFile(string? file)
        {
            if (!string.IsNullOrWhiteSpace(file) && File.Exists(file) && seen.Add(file))
            {
                files.Add(file);
            }
        }

        foreach (var file in compiledRules.WorkspaceFiles)
        {
            AddRuleFile(file);
        }

        foreach (var file in compiledRules.HelperFiles)
        {
            AddRuleFile(file);
        }

        foreach (var file in compiledRules.TargetFiles)
        {
            AddRuleFile(file);
        }

        foreach (var file in compiledRules.ModuleFiles)
        {
            AddRuleFile(file);
        }

        foreach (var module in modules)
        {
            AddRuleFile(module.RuleFilePath);
        }

        return files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Include paths for IntelliSense in the workspace project: those of every module of the target, as the build
    /// compiles each of them.
    /// </summary>
    private List<string> BuildWorkspaceIncludePaths(IReadOnlyList<ModuleRules> modules)
    {
        var environment = new ModuleCompileEnvironment(_projectRoot, modules);
        var paths = new List<string>();

        foreach (var path in modules.SelectMany(environment.GetIncludePaths))
        {
            if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                paths.Add(path);
            }
        }

        paths.Add("$(NMakeIncludeSearchPath)");
        return paths;
    }

    /// <summary>
    /// Definitions for IntelliSense in the workspace project: the build definitions of the variant and the rule
    /// definitions of every module of the target.
    /// </summary>
    private static List<string> BuildWorkspaceDefinitions(
        IReadOnlyList<ModuleRules> modules,
        TargetRules target,
        BuildContext context)
    {
        var environment = new ModuleCompileEnvironment(context.ProjectRoot, modules);

        return ModuleCompileEnvironment.GetBuildDefinitions(context)
            .Concat(modules.SelectMany(module => environment.GetRuleDefinitions(module, target)))
            .Where(IsCompatibleWithGeneratedVisualStudioLinkage)
            .Distinct()
            .ToList();
    }

    private static string GetWorkspaceTargetOutputPath(
        TargetRules target, BuildConfiguration configuration, TargetPlatform platform, TargetArchitecture architecture)
    {
        var outputName = target.OutputName ?? target.Name;
        var descriptor = PlatformRegistry.Get(platform);
        var extension = target.Type switch
        {
            TargetType.Executable when descriptor?.ExecutableExtension != null => descriptor.ExecutableExtension,
            TargetType.SharedLibrary when descriptor?.SharedLibraryExtension != null => descriptor.SharedLibraryExtension,
            TargetType.StaticLibrary when descriptor?.StaticLibraryExtension != null => descriptor.StaticLibraryExtension,
            TargetType.Executable when platform == TargetPlatform.Windows => ".exe",
            TargetType.Executable when platform == TargetPlatform.Android => ".so",
            TargetType.Executable => string.Empty,
            TargetType.SharedLibrary when platform == TargetPlatform.Windows => ".dll",
            TargetType.SharedLibrary when platform == TargetPlatform.Android => ".so",
            TargetType.SharedLibrary => string.Empty,
            TargetType.StaticLibrary when platform == TargetPlatform.Windows => ".lib",
            TargetType.StaticLibrary when platform == TargetPlatform.Android => ".a",
            TargetType.StaticLibrary => string.Empty,
            _ => string.Empty
        };

        var binaryName = platform == TargetPlatform.Android && target.Type != TargetType.StaticLibrary
            ? $"lib{outputName}"
            : outputName;

        return $"Binaries\\{BuildFolders.GetFolderName(platform, architecture, configuration)}\\{binaryName}{extension}";
    }

    /// <summary>
    /// Returns the output path to embed in project metadata (NMakeOutput,
    /// PlasmaBuildOutput, LocalDebuggerCommand). Mirrors the build's rule of
    /// <c>target.OutputDirectory ?? context.OutputDirectory</c>: a target that
    /// overrides its output directory (e.g. editor-generated game projects emit
    /// next to the engine SDK binaries) gets that absolute location; otherwise
    /// the portable $(SolutionDir)-relative convention path is used.
    /// The target must be the variant compiled for the given configuration and
    /// platform, since rules derive the directory from the build context.
    /// </summary>
    private string GetWorkspaceTargetOutputReference(
        TargetRules configTarget,
        BuildConfiguration configuration,
        TargetPlatform platform,
        TargetArchitecture architecture)
    {
        var conventionPath = GetWorkspaceTargetOutputPath(configTarget, configuration, platform, architecture);

        var outputDirectory = configTarget.OutputDirectory;
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            return EscapeXmlAttribute($"$(SolutionDir){conventionPath}");
        }

        var fileName = Path.GetFileName(conventionPath);
        var fullDirectory = Path.IsPathRooted(outputDirectory)
            ? outputDirectory
            : Path.Combine(_projectRoot, outputDirectory);
        var fullPath = Path.GetFullPath(Path.Combine(fullDirectory, fileName));

        var conventionFullPath = Path.GetFullPath(Path.Combine(_projectRoot, conventionPath));
        return string.Equals(fullPath, conventionFullPath, StringComparison.OrdinalIgnoreCase)
            ? EscapeXmlAttribute($"$(SolutionDir){conventionPath}")
            : EscapeXmlAttribute(fullPath);
    }

    private async Task GenerateWorkspaceVcxprojFiltersAsync(
        string filtersPath,
        IReadOnlyList<ModuleRules> modules,
        IReadOnlyList<string> ruleFiles,
        CancellationToken ct)
    {
        var projectDirectory = Path.GetDirectoryName(filtersPath)!;
        var files = new List<(string File, string ItemType, string? Filter)>();
        var filters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var module in modules)
        {
            var sourceDir = Path.Combine(_projectRoot, module.SourceDirectory ?? $"Source/{module.Name}");
            if (!Directory.Exists(sourceDir))
            {
                continue;
            }

            foreach (var source in Directory.GetFiles(sourceDir, "*.cpp", SearchOption.AllDirectories)
                         .Concat(Directory.GetFiles(sourceDir, "*.c", SearchOption.AllDirectories)))
            {
                var filter = GetWorkspaceFilterPath(_projectRoot, source);
                if (!string.IsNullOrEmpty(filter))
                {
                    AddFilterChain(filters, filter);
                }
                files.Add((source, "ClCompile", filter));
            }

            foreach (var header in Directory.GetFiles(sourceDir, "*.h", SearchOption.AllDirectories)
                         .Concat(Directory.GetFiles(sourceDir, "*.hpp", SearchOption.AllDirectories)))
            {
                var filter = GetWorkspaceFilterPath(_projectRoot, header);
                if (!string.IsNullOrEmpty(filter))
                {
                    AddFilterChain(filters, filter);
                }
                files.Add((header, "ClInclude", filter));
            }
        }

        foreach (var ruleFile in ruleFiles)
        {
            var filter = GetWorkspaceFilterPath(_projectRoot, ruleFile);
            if (!string.IsNullOrEmpty(filter))
            {
                AddFilterChain(filters, filter);
            }
            files.Add((ruleFile, "None", filter));
        }

        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine("<Project ToolsVersion=\"4.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");

        sb.AppendLine("  <ItemGroup>");
        foreach (var filter in filters.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine($"    <Filter Include=\"{EscapeXmlAttribute(filter)}\">");
            sb.AppendLine($"      <UniqueIdentifier>{{{GenerateGuid($"WorkspaceFilter:{filter}")}}}</UniqueIdentifier>");
            sb.AppendLine("    </Filter>");
        }
        sb.AppendLine("  </ItemGroup>");

        foreach (var group in files.GroupBy(f => f.ItemType))
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var file in group.OrderBy(f => f.File, StringComparer.OrdinalIgnoreCase))
            {
                var relativePath = Path.GetRelativePath(projectDirectory, file.File);
                sb.AppendLine($"    <{file.ItemType} Include=\"{EscapeXmlAttribute(relativePath)}\">");
                if (!string.IsNullOrEmpty(file.Filter))
                {
                    sb.AppendLine($"      <Filter>{EscapeXmlAttribute(file.Filter)}</Filter>");
                }
                sb.AppendLine($"    </{file.ItemType}>");
            }
            sb.AppendLine("  </ItemGroup>");
        }

        sb.AppendLine("</Project>");

        await File.WriteAllTextAsync(filtersPath, sb.ToString(), ct);
    }

    private static string? GetWorkspaceFilterPath(string projectRoot, string file)
    {
        var relativePath = Path.GetRelativePath(projectRoot, file);
        var directory = Path.GetDirectoryName(relativePath);
        return string.IsNullOrEmpty(directory)
            ? null
            : directory.Replace('/', '\\');
    }

    private static void AddFilterChain(HashSet<string> filters, string filter)
    {
        var parts = filter.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = "";

        foreach (var part in parts)
        {
            current = string.IsNullOrEmpty(current) ? part : $"{current}\\{part}";
            filters.Add(current);
        }
    }

    private async Task GenerateWorkspaceVcxprojUserAsync(
        CompiledRules compiledRules,
        string userPath,
        IReadOnlyList<TargetRules> targets,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine("<Project ToolsVersion=\"Current\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");

        foreach (var target in targets)
        {
            foreach (var config in GeneratorConfigurations)
            {
                var configurationName = GetWorkspaceConfigurationName(target, config);
                foreach (var platform in GetWorkspacePlatformVariants(target))
                {
                    sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{EscapeXmlAttribute(configurationName)}|{platform.VisualStudioPlatform}'\">");
                    if (target.Type == TargetType.Executable)
                    {
                        var outputReference = GetWorkspaceTargetOutputReference(
                            CreateWorkspaceTargetForVariant(compiledRules, target, config, platform),
                            config,
                            platform.Platform,
                            platform.Architecture);
                        sb.AppendLine($"    <LocalDebuggerCommand>{outputReference}</LocalDebuggerCommand>");
                    }
                    sb.AppendLine("    <LocalDebuggerWorkingDirectory>$(SolutionDir)</LocalDebuggerWorkingDirectory>");
                    sb.AppendLine("    <DebuggerFlavor>WindowsLocalDebugger</DebuggerFlavor>");
                    sb.AppendLine("  </PropertyGroup>");
                }
            }
        }

        sb.AppendLine("</Project>");

        await File.WriteAllTextAsync(userPath, sb.ToString(), ct);
    }
}
