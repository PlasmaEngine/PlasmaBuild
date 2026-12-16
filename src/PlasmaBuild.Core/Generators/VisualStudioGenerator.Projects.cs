// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Generators;

// Target generation: one Visual Studio project per module (C++ or C#), with a solution that orders them by
// their dependencies.
public sealed partial class VisualStudioGenerator
{
    // Per-target solutions offer every build configuration on both Windows architectures.
    private static readonly string[] ProjectConfigurations = Enum.GetNames<BuildConfiguration>();
    private static readonly string[] ProjectPlatforms = ["x64", "ARM64"];

    private sealed record SolutionFolderInfo(string Path, string Name, Guid Guid, string? ParentPath);
    private sealed record GeneratedProjectInfo(string ModuleName, string DisplayName, string Path, Guid Guid, bool IsCSharp);

    private Dictionary<BuildConfiguration, Dictionary<string, ModuleRules>> _modulesByConfig = new();
    private Dictionary<BuildConfiguration, TargetRules> _targetsByConfig = new();
    private Dictionary<BuildConfiguration, BuildContext> _contextsByConfig = new();

    /// <summary>
    /// Generates a Visual Studio solution from compiled rules.
    /// </summary>
    public async Task GenerateAsync(
        CompiledRules compiledRules,
        BuildContext baseContext,
        TargetRules target,
        IReadOnlyList<ModuleRules> modules,
        CancellationToken ct = default)
    {
        InstantiateRulesPerConfiguration(compiledRules, baseContext, target, modules);

        var solutionName = target.Name;

        // VS2026 uses the modern XML-based solution format (.slnx); earlier
        // versions use the classic (.sln) format.
        var useSlnx = _version == VisualStudioVersion.VS2026;
        var solutionExtension = useSlnx ? "slnx" : "sln";
        var solutionPath = Path.Combine(_projectRoot, $"{solutionName}.{solutionExtension}");
        var projectsDir = Path.Combine(_projectRoot, "Intermediate", "ProjectFiles");

        Directory.CreateDirectory(projectsDir);

        // Structural module dictionary (Development) for includes, deps, sources
        _moduleDict = modules.ToDictionary(m => m.Name);

        // Generate project files for each module
        var projects = new List<GeneratedProjectInfo>();

        foreach (var module in modules)
        {
            var projectGuid = GenerateGuid(module.Name);
            var projectName = GetVisualStudioProjectName(module.Name);
            
            if (module.IsCSharpProject)
            {
                var projectPath = Path.Combine(projectsDir, projectName, $"{projectName}.csproj");
                await GenerateCsprojAsync(module, projectPath, target, modules, ct);
                projects.Add(new GeneratedProjectInfo(module.Name, projectName, projectPath, projectGuid, true));
            }
            else
            {
                var projectPath = Path.Combine(projectsDir, projectName, $"{projectName}.vcxproj");
                await GenerateVcxprojAsync(module, projectPath, target, modules, ct);
                await GenerateVcxprojFiltersAsync(module, projectPath + ".filters", ct);
                await GenerateVcxprojUserAsync(module, projectPath + ".user", ct);
                projects.Add(new GeneratedProjectInfo(module.Name, projectName, projectPath, projectGuid, false));
            }
        }

        // Generate solution file
        if (useSlnx)
        {
            await GenerateSlnxAsync(solutionPath, solutionName, target, projects, modules, ct);
        }
        else
        {
            await GenerateSolutionAsync(solutionPath, solutionName, target, projects, modules, ct);
        }
    }

    private async Task GenerateSolutionAsync(
        string solutionPath,
        string solutionName,
        TargetRules target,
        List<GeneratedProjectInfo> projects,
        IReadOnlyList<ModuleRules> modules,
        CancellationToken ct)
    {
        var sb = new StringBuilder();

        // Solution header
        var (formatVersion, vsVersion, minVsVersion) = _version switch
        {
            VisualStudioVersion.VS2019 => ("12.00", "16", "10.0.40219.1"),
            VisualStudioVersion.VS2022 => ("12.00", "17", "10.0.40219.1"),
            VisualStudioVersion.VS2026 => ("12.00", "18", "10.0.40219.1"),
            _ => ("12.00", "17", "10.0.40219.1")
        };

        // Project type GUIDs
        const string CppProjectTypeGuid = "8BC9CEB8-8B4A-11D0-8D11-00A0C91BC942";
        const string CSharpProjectTypeGuid = "FAE04EC0-301F-11D3-BF4B-00C04F79EFBC";
        const string SolutionFolderGuid = "2150E333-8FDC-42A3-9474-1A3956D46DE8";

        sb.AppendLine();
        sb.AppendLine($"Microsoft Visual Studio Solution File, Format Version {formatVersion}");
        sb.AppendLine($"# Visual Studio Version {vsVersion}");
        sb.AppendLine($"VisualStudioVersion = {vsVersion}.0.00000.0");
        sb.AppendLine($"MinimumVisualStudioVersion = {minVsVersion}");

        var solutionFolders = BuildSolutionFolders(projects);
        var solutionFolderByPath = solutionFolders.ToDictionary(f => f.Path);

        foreach (var folder in solutionFolders)
        {
            sb.AppendLine($"Project(\"{{{SolutionFolderGuid}}}\") = \"{folder.Name}\", \"{folder.Name}\", \"{{{folder.Guid}}}\"");
            sb.AppendLine("EndProject");
        }

        // Projects with dependencies
        var projectGuids = projects.ToDictionary(p => p.ModuleName, p => p.Guid);

        foreach (var project in projects)
        {
            var relativePath = Path.GetRelativePath(_projectRoot, project.Path);
            var projectTypeGuid = project.IsCSharp ? CSharpProjectTypeGuid : CppProjectTypeGuid;
            
            sb.AppendLine($"Project(\"{{{projectTypeGuid}}}\") = \"{project.DisplayName}\", \"{relativePath}\", \"{{{project.Guid}}}\"");

            // Add project dependencies
            var module = _moduleDict[project.ModuleName];
            var deps = module.PublicDependencies.Concat(module.PrivateDependencies).Concat(module.RuntimeDependencies)
                .Where(d => projectGuids.ContainsKey(d))
                .ToList();

            if (deps.Count > 0)
            {
                sb.AppendLine("\tProjectSection(ProjectDependencies) = postProject");
                foreach (var dep in deps)
                {
                    var depGuid = projectGuids[dep];
                    sb.AppendLine($"\t\t{{{depGuid}}} = {{{depGuid}}}");
                }
                sb.AppendLine("\tEndProjectSection");
            }

            sb.AppendLine("EndProject");
        }

        // Global section
        sb.AppendLine("Global");

        // Solution configuration platforms
        sb.AppendLine("\tGlobalSection(SolutionConfigurationPlatforms) = preSolution");
        foreach (var config in ProjectConfigurations)
        {
            sb.AppendLine($"\t\t{config}|x64 = {config}|x64");
            sb.AppendLine($"\t\t{config}|ARM64 = {config}|ARM64");
        }
        sb.AppendLine("\tEndGlobalSection");

        // Project configuration platforms
        sb.AppendLine("\tGlobalSection(ProjectConfigurationPlatforms) = postSolution");
        foreach (var project in projects)
        {
            foreach (var config in ProjectConfigurations)
            {
                foreach (var platform in ProjectPlatforms)
                {
                    // C# projects use AnyCPU, need to map platforms
                    var projectConfig = project.IsCSharp ? MapToCSharpConfig(config) : config;
                    var projectPlatform = project.IsCSharp ? "Any CPU" : platform;
                    
                    sb.AppendLine($"\t\t{{{project.Guid}}}.{config}|{platform}.ActiveCfg = {projectConfig}|{projectPlatform}");
                    sb.AppendLine($"\t\t{{{project.Guid}}}.{config}|{platform}.Build.0 = {projectConfig}|{projectPlatform}");
                }
            }
        }
        sb.AppendLine("\tEndGlobalSection");

        // Solution properties
        sb.AppendLine("\tGlobalSection(SolutionProperties) = preSolution");
        sb.AppendLine("\t\tHideSolutionNode = FALSE");
        sb.AppendLine("\tEndGlobalSection");

        // Nested projects
        sb.AppendLine("\tGlobalSection(NestedProjects) = preSolution");
        foreach (var folder in solutionFolders)
        {
            if (folder.ParentPath != null && solutionFolderByPath.TryGetValue(folder.ParentPath, out var parentFolder))
            {
                sb.AppendLine($"\t\t{{{folder.Guid}}} = {{{parentFolder.Guid}}}");
            }
        }

        foreach (var project in projects)
        {
            var folderPath = GetModuleSolutionFolderPath(_moduleDict[project.ModuleName]);
            if (folderPath != null && solutionFolderByPath.TryGetValue(folderPath, out var parentFolder))
            {
                sb.AppendLine($"\t\t{{{project.Guid}}} = {{{parentFolder.Guid}}}");
            }
        }
        sb.AppendLine("\tEndGlobalSection");

        // Extensibility globals
        sb.AppendLine("\tGlobalSection(ExtensibilityGlobals) = postSolution");
        sb.AppendLine($"\t\tSolutionGuid = {{{GenerateGuid(solutionName)}}}");
        sb.AppendLine("\tEndGlobalSection");

        sb.AppendLine("EndGlobal");

        await File.WriteAllTextAsync(solutionPath, sb.ToString(), ct);
    }

    private async Task GenerateSlnxAsync(
        string solutionPath,
        string solutionName,
        TargetRules target,
        List<GeneratedProjectInfo> projects,
        IReadOnlyList<ModuleRules> modules,
        CancellationToken ct)
    {
        // The .slnx format is the modern, XML-based solution format used by
        // Visual Studio 2026. Projects are referenced by relative path and grouped
        // into <Folder> elements instead of the GUID-based sections used by .sln.
        var sb = new StringBuilder();

        var solutionFolders = BuildSolutionFolders(projects);
        var projectsByFolder = projects
            .GroupBy(p => GetModuleSolutionFolderPath(_moduleDict[p.ModuleName]) ?? string.Empty)
            .ToDictionary(g => g.Key, g => g.OrderBy(p => p.DisplayName).ToList());
        var projectPathByName = projects.ToDictionary(
            p => p.ModuleName,
            p => Path.GetRelativePath(_projectRoot, p.Path).Replace('\\', '/'));

        sb.AppendLine("<Solution>");

        // Declare the available build types and platforms.
        sb.AppendLine("  <Configurations>");
        foreach (var config in ProjectConfigurations)
        {
            sb.AppendLine($"    <BuildType Name=\"{config}\" />");
        }
        foreach (var platform in ProjectPlatforms)
        {
            sb.AppendLine($"    <Platform Name=\"{platform}\" />");
        }
        sb.AppendLine("  </Configurations>");

        void WriteProject(string indent, GeneratedProjectInfo project)
        {
            var relativePath = Path.GetRelativePath(_projectRoot, project.Path).Replace('\\', '/');
            var module = _moduleDict[project.ModuleName];
            var dependencies = module.PublicDependencies.Concat(module.PrivateDependencies).Concat(module.RuntimeDependencies)
                .Where(projectPathByName.ContainsKey)
                .Distinct()
                .OrderBy(dep => projectPathByName[dep])
                .ToList();

            if (dependencies.Count == 0)
            {
                sb.AppendLine($"{indent}<Project Path=\"{EscapeXmlAttribute(relativePath)}\" />");
                return;
            }

            sb.AppendLine($"{indent}<Project Path=\"{EscapeXmlAttribute(relativePath)}\">");
            foreach (var dependency in dependencies)
            {
                sb.AppendLine($"{indent}  <BuildDependency Project=\"{EscapeXmlAttribute(projectPathByName[dependency])}\" />");
            }
            sb.AppendLine($"{indent}</Project>");
        }

        if (projectsByFolder.TryGetValue(string.Empty, out var rootProjects))
        {
            foreach (var project in rootProjects)
            {
                WriteProject("  ", project);
            }
        }

        foreach (var folder in solutionFolders)
        {
            var folderName = folder.Path.Replace('\\', '/');
            if (!projectsByFolder.TryGetValue(folder.Path, out var folderProjects))
            {
                sb.AppendLine($"  <Folder Name=\"/{EscapeXmlAttribute(folderName)}/\" />");
                continue;
            }

            sb.AppendLine($"  <Folder Name=\"/{EscapeXmlAttribute(folderName)}/\">");
            foreach (var project in folderProjects)
            {
                WriteProject("    ", project);
            }
            sb.AppendLine("  </Folder>");
        }

        sb.AppendLine("</Solution>");

        await File.WriteAllTextAsync(solutionPath, sb.ToString(), ct);
    }

    private static string MapToCSharpConfig(string config) => config switch
    {
        "Debug" => "Debug",
        "Development" => "Release",
        "Release" => "Release",
        "Shipping" => "Release",
        _ => "Debug"
    };

    private List<SolutionFolderInfo> BuildSolutionFolders(List<GeneratedProjectInfo> projects)
    {
        var folderPaths = new HashSet<string>();

        foreach (var project in projects)
        {
            var folderPath = GetModuleSolutionFolderPath(_moduleDict[project.ModuleName]);
            if (folderPath == null)
            {
                continue;
            }

            foreach (var path in EnumerateFolderChain(folderPath))
            {
                folderPaths.Add(path);
            }
        }

        return folderPaths
            .OrderBy(path => path)
            .Select(path => new SolutionFolderInfo(
                Path: path,
                Name: Path.GetFileName(path),
                Guid: GenerateGuid($"SolutionFolder:{path}"),
                ParentPath: GetParentFolderPath(path)))
            .ToList();
    }

    private string? GetModuleSolutionFolderPath(ModuleRules module)
    {
        return GetVisualStudioSolutionFolderPath(_projectRoot, module.RuleFilePath);
    }

    public static string GetVisualStudioProjectName(string moduleName)
    {
        const string suffix = "Module";
        return moduleName.EndsWith(suffix, StringComparison.Ordinal) && moduleName.Length > suffix.Length
            ? moduleName[..^suffix.Length]
            : moduleName;
    }

    public static string? GetVisualStudioSolutionFolderPath(string projectRoot, string? ruleFilePath)
    {
        if (string.IsNullOrWhiteSpace(ruleFilePath))
        {
            return null;
        }

        var ruleDirectory = Path.GetDirectoryName(ruleFilePath);
        if (string.IsNullOrEmpty(ruleDirectory))
        {
            return null;
        }

        var relativePath = Path.GetRelativePath(projectRoot, ruleDirectory);
        if (relativePath == "." || relativePath.StartsWith("..", StringComparison.Ordinal))
        {
            return null;
        }

        return relativePath.Replace('/', '\\');
    }

    private static IEnumerable<string> EnumerateFolderChain(string folderPath)
    {
        var parts = folderPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = "";

        foreach (var part in parts)
        {
            current = string.IsNullOrEmpty(current) ? part : $"{current}\\{part}";
            yield return current;
        }
    }

    private static string? GetParentFolderPath(string folderPath)
    {
        var index = folderPath.LastIndexOf('\\');
        return index < 0 ? null : folderPath[..index];
    }

    #region C# Project Generation

    private async Task GenerateCsprojAsync(
        ModuleRules module,
        string projectPath,
        TargetRules target,
        IReadOnlyList<ModuleRules> allModules,
        CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);

        var sourceDir = Path.Combine(_projectRoot, module.SourceDirectory ?? $"Source/{module.Name}");

        var sb = new StringBuilder();
        sb.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
        sb.AppendLine();

        // Property Group
        sb.AppendLine("  <PropertyGroup>");
        
        // Output type
        var outputType = module.Type switch
        {
            ModuleType.Runtime => "Exe",
            ModuleType.Editor => "Exe",
            ModuleType.ThirdParty => "Library",
            _ => "Library"
        };
        sb.AppendLine($"    <OutputType>{outputType}</OutputType>");

        sb.AppendLine($"    <TargetFramework>{GetTargetFrameworkMoniker(module.TargetFramework)}</TargetFramework>");
        sb.AppendLine($"    <LangVersion>{GetLangVersion(module.CSharpVersion)}</LangVersion>");

        // Nullable
        sb.AppendLine($"    <Nullable>{(module.EnableNullable ? "enable" : "disable")}</Nullable>");
        sb.AppendLine($"    <ImplicitUsings>{(module.ImplicitUsings ? "enable" : "disable")}</ImplicitUsings>");

        // Treat warnings as errors
        if (module.TreatWarningsAsErrors)
        {
            sb.AppendLine("    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>");
        }

        // Root namespace
        sb.AppendLine($"    <RootNamespace>{EscapeXmlAttribute(module.Name)}</RootNamespace>");
        sb.AppendLine($"    <AssemblyName>{EscapeXmlAttribute(module.Name)}</AssemblyName>");

        // Output paths
        sb.AppendLine("    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>");
        sb.AppendLine("    <OutputPath>$(SolutionDir)Binaries\\$(Configuration)\\</OutputPath>");
        
        sb.AppendLine("  </PropertyGroup>");
        sb.AppendLine();

        // Debug configuration
        sb.AppendLine("  <PropertyGroup Condition=\"'$(Configuration)'=='Debug'\">");
        sb.AppendLine("    <DefineConstants>DEBUG;TRACE;PLASMABUILD_CONFIG_DEBUG</DefineConstants>");
        sb.AppendLine("    <Optimize>false</Optimize>");
        sb.AppendLine("    <DebugType>full</DebugType>");
        sb.AppendLine("  </PropertyGroup>");
        sb.AppendLine();

        // Release configuration
        sb.AppendLine("  <PropertyGroup Condition=\"'$(Configuration)'=='Release'\">");
        sb.AppendLine("    <DefineConstants>TRACE;PLASMABUILD_CONFIG_SHIPPING</DefineConstants>");
        sb.AppendLine("    <Optimize>true</Optimize>");
        sb.AppendLine("    <DebugType>pdbonly</DebugType>");
        sb.AppendLine("  </PropertyGroup>");
        sb.AppendLine();

        // Source files - use wildcard includes
        sb.AppendLine("  <ItemGroup>");
        var relativeSourceDir = Path.GetRelativePath(Path.GetDirectoryName(projectPath)!, sourceDir);
        sb.AppendLine($"    <Compile Include=\"{EscapeXmlAttribute(relativeSourceDir)}\\**\\*.cs\" />");
        sb.AppendLine("  </ItemGroup>");
        sb.AppendLine();

        // Package references
        if (module.PackageReferences.Count > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var package in module.PackageReferences)
            {
                var parts = package.Split('/');
                var packageName = parts[0];
                var version = parts.Length > 1 ? parts[1] : "*";
                sb.AppendLine($"    <PackageReference Include=\"{EscapeXmlAttribute(packageName)}\" Version=\"{EscapeXmlAttribute(version)}\" />");
            }
            sb.AppendLine("  </ItemGroup>");
            sb.AppendLine();
        }

        // Project references
        var deps = module.PublicDependencies.Concat(module.PrivateDependencies)
            .Where(d => _moduleDict.ContainsKey(d) && _moduleDict[d].IsCSharpProject)
            .ToList();

        if (deps.Count > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var dep in deps)
            {
                var depProjectName = GetVisualStudioProjectName(dep);
                var depPath = Path.Combine(_projectRoot, "Intermediate", "ProjectFiles", depProjectName, $"{depProjectName}.csproj");
                var relDepPath = Path.GetRelativePath(Path.GetDirectoryName(projectPath)!, depPath);
                sb.AppendLine($"    <ProjectReference Include=\"{EscapeXmlAttribute(relDepPath)}\" />");
            }
            sb.AppendLine("  </ItemGroup>");
            sb.AppendLine();
        }

        // Assembly references
        if (module.AssemblyReferences.Count > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var assembly in module.AssemblyReferences)
            {
                sb.AppendLine($"    <Reference Include=\"{EscapeXmlAttribute(assembly)}\" />");
            }
            sb.AppendLine("  </ItemGroup>");
            sb.AppendLine();
        }

        sb.AppendLine("</Project>");

        await File.WriteAllTextAsync(projectPath, sb.ToString(), ct);
    }

    #endregion

    #region C++ Project Generation

    private async Task GenerateVcxprojAsync(
        ModuleRules module,
        string projectPath,
        TargetRules target,
        IReadOnlyList<ModuleRules> allModules,
        CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);

        var projectGuid = GenerateGuid(module.Name);
        var sourceDir = Path.Combine(_projectRoot, module.SourceDirectory ?? $"Source/{module.Name}");

        // Collect source files
        var sourceFiles = new List<string>();
        var headerFiles = new List<string>();
        var uiFiles = new List<string>();
        var resourceFiles = new List<string>();

        if (Directory.Exists(sourceDir))
        {
            sourceFiles.AddRange(Directory.GetFiles(sourceDir, "*.cpp", SearchOption.AllDirectories));
            sourceFiles.AddRange(Directory.GetFiles(sourceDir, "*.c", SearchOption.AllDirectories));
            headerFiles.AddRange(Directory.GetFiles(sourceDir, "*.h", SearchOption.AllDirectories));
            headerFiles.AddRange(Directory.GetFiles(sourceDir, "*.hpp", SearchOption.AllDirectories));

            // Qt-specific files
            if (module.IsQtProject)
            {
                uiFiles.AddRange(Directory.GetFiles(sourceDir, "*.ui", SearchOption.AllDirectories));
                resourceFiles.AddRange(Directory.GetFiles(sourceDir, "*.qrc", SearchOption.AllDirectories));
            }
        }

        var toolsVersion = _version switch
        {
            VisualStudioVersion.VS2019 => "16.0",
            VisualStudioVersion.VS2022 => "17.0",
            VisualStudioVersion.VS2026 => "18.0",
            _ => "17.0"
        };

        var platformToolset = _version switch
        {
            VisualStudioVersion.VS2019 => "v142",
            VisualStudioVersion.VS2022 => "v143",
            VisualStudioVersion.VS2026 => "v145",
            _ => "v143"
        };

        // Determine if this module is the "main" module that produces the executable
        var isMainModule = IsVisualStudioMainModule(module, target, allModules);

        var configType = GetVisualStudioConfigurationType(module, target.Type, isMainModule);

        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine($"<Project DefaultTargets=\"Build\" ToolsVersion=\"{toolsVersion}\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");

        // Item group for configurations
        sb.AppendLine("  <ItemGroup Label=\"ProjectConfigurations\">");
        foreach (var config in ProjectConfigurations)
        {
            foreach (var platform in ProjectPlatforms)
            {
                sb.AppendLine($"    <ProjectConfiguration Include=\"{config}|{platform}\">");
                sb.AppendLine($"      <Configuration>{config}</Configuration>");
                sb.AppendLine($"      <Platform>{platform}</Platform>");
                sb.AppendLine("    </ProjectConfiguration>");
            }
        }
        sb.AppendLine("  </ItemGroup>");

        // Globals
        sb.AppendLine("  <PropertyGroup Label=\"Globals\">");
        sb.AppendLine($"    <VCProjectVersion>{toolsVersion}</VCProjectVersion>");
        sb.AppendLine($"    <ProjectGuid>{{{projectGuid}}}</ProjectGuid>");
        sb.AppendLine($"    <RootNamespace>{EscapeXmlAttribute(module.Name)}</RootNamespace>");
        sb.AppendLine($"    <WindowsTargetPlatformVersion>10.0</WindowsTargetPlatformVersion>");
        
        // Qt-specific globals
        if (module.IsQtProject)
        {
            sb.AppendLine($"    <Keyword>QtVS_v304</Keyword>");
            sb.AppendLine($"    <QtMsBuild Condition=\"'$(QtMsBuild)'==''\">"
                + "$(MSBuildProjectDirectory)\\QtMsBuild</QtMsBuild>");
        }
        
        sb.AppendLine("  </PropertyGroup>");

        sb.AppendLine("  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.Default.props\" />");

        // Configuration property groups
        foreach (var config in ProjectConfigurations)
        {
            foreach (var platform in ProjectPlatforms)
            {
                var useDebugLibs = config == "Debug" ? "true" : "false";

                sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{config}|{platform}'\" Label=\"Configuration\">");
                sb.AppendLine($"    <ConfigurationType>{configType}</ConfigurationType>");
                sb.AppendLine($"    <UseDebugLibraries>{useDebugLibs}</UseDebugLibraries>");
                sb.AppendLine($"    <PlatformToolset>{platformToolset}</PlatformToolset>");
                sb.AppendLine("    <CharacterSet>Unicode</CharacterSet>");
                if (config != "Debug")
                {
                    sb.AppendLine("    <WholeProgramOptimization>true</WholeProgramOptimization>");
                }
                sb.AppendLine("  </PropertyGroup>");
            }
        }

        sb.AppendLine("  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.props\" />");

        // Qt properties import
        if (module.IsQtProject)
        {
            sb.AppendLine("  <ImportGroup Condition=\"Exists('$(QtMsBuild)\\qt_defaults.props')\">");
            sb.AppendLine("    <Import Project=\"$(QtMsBuild)\\qt_defaults.props\" />");
            sb.AppendLine("  </ImportGroup>");
        }

        sb.AppendLine("  <ImportGroup Label=\"ExtensionSettings\">");
        sb.AppendLine("  </ImportGroup>");

        // Property sheets
        foreach (var config in ProjectConfigurations)
        {
            foreach (var platform in ProjectPlatforms)
            {
                sb.AppendLine($"  <ImportGroup Label=\"PropertySheets\" Condition=\"'$(Configuration)|$(Platform)'=='{config}|{platform}'\">");
                sb.AppendLine("    <Import Project=\"$(UserRootDir)\\Microsoft.Cpp.$(Platform).user.props\" Condition=\"exists('$(UserRootDir)\\Microsoft.Cpp.$(Platform).user.props')\" Label=\"LocalAppDataPlatform\" />");
                sb.AppendLine("  </ImportGroup>");
            }
        }

        sb.AppendLine("  <PropertyGroup Label=\"UserMacros\" />");

        // Qt settings
        if (module.IsQtProject)
        {
            foreach (var config in ProjectConfigurations)
            {
                foreach (var platform in ProjectPlatforms)
                {
                    sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{config}|{platform}'\">");
                    sb.AppendLine($"    <QtInstall>{EscapeXmlAttribute(GetQtInstallName(module))}</QtInstall>");
                    sb.AppendLine($"    <QtModules>{EscapeXmlAttribute(string.Join(";", module.QtModules.Select(m => $"qt{m.ToLowerInvariant()}")))}</QtModules>");
                    if (module.EnableMoc) sb.AppendLine("    <QtMocEnabled>true</QtMocEnabled>");
                    if (module.EnableUic) sb.AppendLine("    <QtUicEnabled>true</QtUicEnabled>");
                    if (module.EnableRcc) sb.AppendLine("    <QtRccEnabled>true</QtRccEnabled>");
                    sb.AppendLine("  </PropertyGroup>");
                }
            }
        }

        // Output directories
        foreach (var config in ProjectConfigurations)
        {
            foreach (var platform in ProjectPlatforms)
            {
                sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{config}|{platform}'\">");
                sb.AppendLine($"    <OutDir>{EscapeXmlAttribute(GetProjectOutputDirectory(config, platform))}</OutDir>");
                sb.AppendLine($"    <IntDir>$(SolutionDir)Intermediate\\$(ProjectName)\\$(Configuration)\\</IntDir>");
                sb.AppendLine($"    <TargetName>{EscapeXmlAttribute(module.Name)}</TargetName>");
                sb.AppendLine("  </PropertyGroup>");
            }
        }

        // Build all include paths including dependencies
        var allIncludePaths = BuildIncludePaths(module);

        // Add Qt include paths
        if (module.IsQtProject)
        {
            allIncludePaths.InsertRange(0, GetQtIncludePaths(module));
        }

        // Compiler/Linker settings
        foreach (var config in ProjectConfigurations)
        {
            var buildConfig = ParseBuildConfiguration(config);
            var configTarget = _targetsByConfig[buildConfig];
            var configModule = _modulesByConfig[buildConfig][module.Name];
            var allDefinitions = BuildDefinitions(configModule, configTarget, buildConfig);

            foreach (var platform in ProjectPlatforms)
            {
                // As in the build: only Debug is unoptimised, and debug information follows the target.
                var optimization = config == "Debug" ? "Disabled" : "MaxSpeed";
                var runtimeLib = config == "Debug" ? "MultiThreadedDebugDLL" : "MultiThreadedDLL";
                var debugInfo = configTarget.GenerateDebugInfo ? "true" : "false";

                var definitions = new List<string>(allDefinitions);

                // Qt definitions
                if (module.IsQtProject)
                {
                    definitions.Add("QT_CORE_LIB");
                    if (module.QtModules.Any(m => m.Equals("Widgets", StringComparison.OrdinalIgnoreCase)))
                        definitions.Add("QT_WIDGETS_LIB");
                    if (module.QtModules.Any(m => m.Equals("Gui", StringComparison.OrdinalIgnoreCase)))
                        definitions.Add("QT_GUI_LIB");
                }
                
                definitions.Add("%(PreprocessorDefinitions)");

                var includePaths = new List<string>(allIncludePaths);
                includePaths.Add("%(AdditionalIncludeDirectories)");

                sb.AppendLine($"  <ItemDefinitionGroup Condition=\"'$(Configuration)|$(Platform)'=='{config}|{platform}'\">");
                sb.AppendLine("    <ClCompile>");
                sb.AppendLine($"      <Optimization>{optimization}</Optimization>");
                sb.AppendLine($"      <AdditionalIncludeDirectories>{EscapeXmlAttribute(string.Join(";", includePaths))}</AdditionalIncludeDirectories>");
                sb.AppendLine($"      <PreprocessorDefinitions>{EscapeXmlAttribute(MsBuildPreprocessorDefinitionFormatter.FormatDefinitions(definitions))}</PreprocessorDefinitions>");
                sb.AppendLine("      <ConformanceMode>true</ConformanceMode>");

                var cppStd = module.CppStandard switch
                {
                    CppStandard.Cpp14 => "stdcpp14",
                    CppStandard.Cpp17 => "stdcpp17",
                    CppStandard.Cpp20 => "stdcpp20",
                    CppStandard.Cpp23 => "stdcpplatest",
                    CppStandard.Latest => "stdcpplatest",
                    _ => "stdcpp20"
                };
                sb.AppendLine($"      <LanguageStandard>{cppStd}</LanguageStandard>");

                sb.AppendLine($"      <RuntimeLibrary>{runtimeLib}</RuntimeLibrary>");

                var warningLevel = module.WarningLevel switch
                {
                    WarningLevel.Off => "TurnOffAllWarnings",
                    WarningLevel.Level1 => "Level1",
                    WarningLevel.Level2 => "Level2",
                    WarningLevel.Level3 => "Level3",
                    WarningLevel.Level4 => "Level4",
                    WarningLevel.EnableAll => "EnableAllWarnings",
                    _ => "Level4"
                };
                sb.AppendLine($"      <WarningLevel>{warningLevel}</WarningLevel>");

                if (module.TreatWarningsAsErrors)
                {
                    sb.AppendLine("      <TreatWarningAsError>true</TreatWarningAsError>");
                }

                sb.AppendLine($"      <ExceptionHandling>{(module.EnableExceptions ? "Sync" : "false")}</ExceptionHandling>");
                sb.AppendLine($"      <RuntimeTypeInfo>{(module.EnableRTTI ? "true" : "false")}</RuntimeTypeInfo>");
                sb.AppendLine("      <MultiProcessorCompilation>true</MultiProcessorCompilation>");

                if (config == "Debug")
                {
                    sb.AppendLine("      <DebugInformationFormat>ProgramDatabase</DebugInformationFormat>");
                    sb.AppendLine("      <BasicRuntimeChecks>EnableFastChecks</BasicRuntimeChecks>");
                }
                else
                {
                    sb.AppendLine("      <FunctionLevelLinking>true</FunctionLevelLinking>");
                    sb.AppendLine("      <IntrinsicFunctions>true</IntrinsicFunctions>");
                }

                sb.AppendLine("    </ClCompile>");

                sb.AppendLine("    <Link>");
                sb.AppendLine("      <SubSystem>Console</SubSystem>");
                sb.AppendLine($"      <GenerateDebugInformation>{debugInfo}</GenerateDebugInformation>");
                if (config == "Shipping")
                {
                    sb.AppendLine("      <EnableCOMDATFolding>true</EnableCOMDATFolding>");
                    sb.AppendLine("      <OptimizeReferences>true</OptimizeReferences>");
                    sb.AppendLine("      <LinkTimeCodeGeneration>UseLinkTimeCodeGeneration</LinkTimeCodeGeneration>");
                }

                var linkerFlags = CollectAdditionalLinkerFlags(module);
                if (linkerFlags.Count > 0)
                {
                    sb.AppendLine($"      <AdditionalOptions>{EscapeXmlAttribute(string.Join(" ", linkerFlags))} %(AdditionalOptions)</AdditionalOptions>");
                }

                // Collect all libraries
                var libs = CollectModuleDependencyLibraries(module, config, platform)
                    .Concat(CollectModuleLibraries(module))
                    .Concat(CollectSystemLibraries(module))
                    .Select(NormalizeVisualStudioLibraryName)
                    .ToList();
                
                // Add Qt libraries
                if (module.IsQtProject)
                {
                    libs.AddRange(GetQtLibraries(module, config));
                }
                
                libs.Add("%(AdditionalDependencies)");
                sb.AppendLine($"      <AdditionalDependencies>{EscapeXmlAttribute(string.Join(";", libs))}</AdditionalDependencies>");

                // Qt library paths
                if (module.IsQtProject)
                {
                    sb.AppendLine($"      <AdditionalLibraryDirectories>{EscapeXmlAttribute(GetQtLibPath(module))};%(AdditionalLibraryDirectories)</AdditionalLibraryDirectories>");
                }

                sb.AppendLine("    </Link>");

                // Librarian settings for static libraries
                if (configType == "StaticLibrary")
                {
                    sb.AppendLine("    <Lib>");
                    sb.AppendLine("    </Lib>");
                }

                sb.AppendLine("  </ItemDefinitionGroup>");
            }
        }

        // Source files
        sb.AppendLine("  <ItemGroup>");
        foreach (var source in sourceFiles)
        {
            var relativePath = Path.GetRelativePath(Path.GetDirectoryName(projectPath)!, source);
            sb.AppendLine($"    <ClCompile Include=\"{EscapeXmlAttribute(relativePath)}\" />");
        }
        sb.AppendLine("  </ItemGroup>");

        // Header files
        sb.AppendLine("  <ItemGroup>");
        foreach (var header in headerFiles)
        {
            var relativePath = Path.GetRelativePath(Path.GetDirectoryName(projectPath)!, header);
            sb.AppendLine($"    <ClInclude Include=\"{EscapeXmlAttribute(relativePath)}\" />");
        }
        sb.AppendLine("  </ItemGroup>");

        // Qt UI files
        if (uiFiles.Count > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var ui in uiFiles)
            {
                var relativePath = Path.GetRelativePath(Path.GetDirectoryName(projectPath)!, ui);
                sb.AppendLine($"    <QtUic Include=\"{EscapeXmlAttribute(relativePath)}\" />");
            }
            sb.AppendLine("  </ItemGroup>");
        }

        // Qt Resource files
        if (resourceFiles.Count > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var qrc in resourceFiles)
            {
                var relativePath = Path.GetRelativePath(Path.GetDirectoryName(projectPath)!, qrc);
                sb.AppendLine($"    <QtRcc Include=\"{EscapeXmlAttribute(relativePath)}\" />");
            }
            sb.AppendLine("  </ItemGroup>");
        }

        // Project references for direct dependencies
        var deps = module.PublicDependencies.Concat(module.PrivateDependencies)
            .Where(d => _moduleDict.ContainsKey(d) && !_moduleDict[d].IsCSharpProject)
            .Distinct()
            .ToList();

        if (deps.Count > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var dep in deps)
            {
                var depGuid = GenerateGuid(dep);
                var depProjectName = GetVisualStudioProjectName(dep);
                var depPath = Path.Combine(_projectRoot, "Intermediate", "ProjectFiles", depProjectName, $"{depProjectName}.vcxproj");
                var relDepPath = Path.GetRelativePath(Path.GetDirectoryName(projectPath)!, depPath);
                sb.AppendLine($"    <ProjectReference Include=\"{EscapeXmlAttribute(relDepPath)}\">");
                sb.AppendLine($"      <Project>{{{depGuid}}}</Project>");
                sb.AppendLine("      <LinkLibraryDependencies>false</LinkLibraryDependencies>");
                sb.AppendLine("    </ProjectReference>");
            }
            sb.AppendLine("  </ItemGroup>");
        }

        sb.AppendLine("  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.targets\" />");

        // Qt targets
        if (module.IsQtProject)
        {
            sb.AppendLine("  <ImportGroup Condition=\"Exists('$(QtMsBuild)\\qt.targets')\">");
            sb.AppendLine("    <Import Project=\"$(QtMsBuild)\\qt.targets\" />");
            sb.AppendLine("  </ImportGroup>");
        }

        sb.AppendLine("  <ImportGroup Label=\"ExtensionTargets\">");
        sb.AppendLine("  </ImportGroup>");
        sb.AppendLine("</Project>");

        await File.WriteAllTextAsync(projectPath, sb.ToString(), ct);
    }

    #endregion

    #region Qt Support

    private string GetQtInstallName(ModuleRules module)
    {
        // Return the Qt install identifier for Qt VS Tools
        return module.QtVersion switch
        {
            QtVersion.Qt5 => "5.15.2_msvc2019_64",
            QtVersion.Qt6 => "6.8.3_msvc2022_64",
            _ => "6.8.3_msvc2022_64"
        };
    }

    private List<string> GetQtIncludePaths(ModuleRules module)
    {
        var qtPath = module.QtPath ?? GetDefaultQtPath(module.QtVersion);
        var paths = new List<string>
        {
            Path.Combine(qtPath, "include")
        };

        foreach (var mod in module.QtModules)
        {
            paths.Add(Path.Combine(qtPath, "include", $"Qt{mod}"));
        }

        return paths;
    }

    private string GetQtLibPath(ModuleRules module)
    {
        var qtPath = module.QtPath ?? GetDefaultQtPath(module.QtVersion);
        return Path.Combine(qtPath, "lib");
    }

    private List<string> GetQtLibraries(ModuleRules module, string config)
    {
        var libs = new List<string>();
        var suffix = config == "Debug" ? "d" : "";

        foreach (var mod in module.QtModules)
        {
            var majorVersion = module.QtVersion == QtVersion.Qt5 ? "5" : "6";
            libs.Add($"Qt{majorVersion}{mod}{suffix}.lib");
        }

        return libs;
    }

    private string GetDefaultQtPath(QtVersion version)
    {
        // Check environment variable first
        var qtDir = Environment.GetEnvironmentVariable("QTDIR");
        if (!string.IsNullOrEmpty(qtDir))
            return qtDir;

        // Default paths
        return version switch
        {
            QtVersion.Qt5 => "C:\\Qt\\5.15.2\\msvc2019_64",
            QtVersion.Qt6 => "C:\\Qt\\6.8.3\\msvc2022_64",
            _ => "C:\\Qt\\6.8.3\\msvc2022_64"
        };
    }

    #endregion

    #region Helper Methods

    private List<string> BuildIncludePaths(ModuleRules module) =>
        new ModuleCompileEnvironment(_projectRoot, _moduleDict).GetIncludePaths(module).ToList();

    private void InstantiateRulesPerConfiguration(
        CompiledRules compiledRules,
        BuildContext baseContext,
        TargetRules structuralTarget,
        IReadOnlyList<ModuleRules> structuralModules)
    {
        var structuralNames = structuralModules.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targetTypeName = structuralTarget.GetType().Name;

        _modulesByConfig = new Dictionary<BuildConfiguration, Dictionary<string, ModuleRules>>();
        _targetsByConfig = new Dictionary<BuildConfiguration, TargetRules>();
        _contextsByConfig = new Dictionary<BuildConfiguration, BuildContext>();

        foreach (var config in Enum.GetValues<BuildConfiguration>())
        {
            var context = new BuildContext
            {
                Platform = baseContext.Platform,
                Architecture = baseContext.Architecture,
                Configuration = config,
                ProjectRoot = baseContext.ProjectRoot,
                IntermediateDirectory = baseContext.IntermediateDirectory,
                OutputDirectory = baseContext.OutputDirectory,
                ParallelJobs = baseContext.ParallelJobs,
                UseUnityBuild = baseContext.UseUnityBuild,
                UsePCH = baseContext.UsePCH,
                UseIncrementalLinking = baseContext.UseIncrementalLinking,
                UseDistributedBuild = baseContext.UseDistributedBuild,
                CoordinatorAddress = baseContext.CoordinatorAddress,
                GlobalDefinitions = baseContext.GlobalDefinitions
            };

            var allModules = compiledRules.CreateModuleRules(context);
            var configModules = allModules
                .Where(m => structuralNames.Contains(m.Name))
                .ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);

            _modulesByConfig[config] = configModules;

            var targets = compiledRules.CreateTargetRules(context);
            var configTarget = targets.FirstOrDefault(t => t.GetType().Name == targetTypeName)
                ?? targets.FirstOrDefault(t => t.Name.Equals(structuralTarget.Name, StringComparison.OrdinalIgnoreCase))
                ?? targets.First();

            _targetsByConfig[config] = configTarget;
            _contextsByConfig[config] = context;
        }
    }

    private List<string> BuildDefinitions(
        ModuleRules module,
        TargetRules target,
        BuildConfiguration buildConfig)
    {
        var environment = new ModuleCompileEnvironment(_projectRoot, _modulesByConfig[buildConfig].Values);
        return environment.GetDefinitions(module, target, _contextsByConfig[buildConfig])
            .Where(IsCompatibleWithGeneratedVisualStudioLinkage)
            .ToList();
    }

    /// <summary>
    /// The target framework moniker a generated C# project builds against; .NET 10 unless the module picks another.
    /// </summary>
    internal static string GetTargetFrameworkMoniker(DotNetFramework framework) => framework switch
    {
        DotNetFramework.Net60 => "net6.0",
        DotNetFramework.Net70 => "net7.0",
        DotNetFramework.Net80 => "net8.0",
        DotNetFramework.Net90 => "net9.0",
        DotNetFramework.Net100 => "net10.0",
        DotNetFramework.NetStandard20 => "netstandard2.0",
        DotNetFramework.NetStandard21 => "netstandard2.1",
        _ => "net10.0"
    };

    /// <summary>
    /// The LangVersion of a generated C# project.
    /// </summary>
    internal static string GetLangVersion(CSharpVersion version) => version switch
    {
        CSharpVersion.CSharp10 => "10.0",
        CSharpVersion.CSharp11 => "11.0",
        CSharpVersion.CSharp12 => "12.0",
        CSharpVersion.CSharp13 => "13.0",
        CSharpVersion.CSharp14 => "14.0",
        _ => "latest"
    };

    internal static string GetVisualStudioConfigurationType(
        ModuleRules module,
        TargetType targetType,
        bool isMainModule)
    {
        return module.GeneratedOutputType switch
        {
            ModuleOutputType.SharedLibrary => "DynamicLibrary",
            ModuleOutputType.StaticLibrary => "StaticLibrary",
            _ => isMainModule
                ? targetType switch
                {
                    TargetType.Executable => "Application",
                    TargetType.SharedLibrary => "DynamicLibrary",
                    TargetType.StaticLibrary => "StaticLibrary",
                    _ => "Application"
                }
                : "StaticLibrary"
        };
    }

    internal static bool IsVisualStudioMainModule(
        ModuleRules module,
        TargetRules target,
        IReadOnlyList<ModuleRules> allModules)
    {
        if (target.RuntimeDependencies.Contains(module.Name, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var dependedOnBy = allModules.Where(m =>
            m.PublicDependencies.Contains(module.Name, StringComparer.OrdinalIgnoreCase) ||
            m.PrivateDependencies.Contains(module.Name, StringComparer.OrdinalIgnoreCase) ||
            m.RuntimeDependencies.Contains(module.Name, StringComparer.OrdinalIgnoreCase)).ToList();

        return dependedOnBy.Count == 0 &&
            (module.PublicDependencies.Count > 0 || module.PrivateDependencies.Count > 0);
    }

    private static BuildConfiguration ParseBuildConfiguration(string config) =>
        Enum.TryParse<BuildConfiguration>(config, out var configuration) ? configuration : BuildConfiguration.Development;

    // Output folder of a configuration and Visual Studio platform (x64 or ARM64), named as the build names it, such as
    // Binaries\Windows_Development or Binaries\Windows_ARM64_Development.
    private string GetProjectOutputDirectory(string config, string visualStudioPlatform)
    {
        var architecture = string.Equals(visualStudioPlatform, "ARM64", StringComparison.OrdinalIgnoreCase)
            ? TargetArchitecture.ARM64
            : TargetArchitecture.X64;
        var platform = _contextsByConfig[ParseBuildConfiguration(config)].Platform;
        return $"$(SolutionDir)Binaries\\{BuildFolders.GetFolderName(platform, architecture, config)}\\";
    }


    private List<string> CollectSystemLibraries(ModuleRules module)
    {
        var libs = new List<string>();
        var visited = new HashSet<string>();

        void AddModuleLibs(ModuleRules mod)
        {
            if (visited.Contains(mod.Name))
                return;
            visited.Add(mod.Name);

            libs.AddRange(mod.PublicSystemLibraries);

            foreach (var depName in mod.PublicDependencies.Concat(mod.PrivateDependencies))
            {
                if (_moduleDict.TryGetValue(depName, out var depModule))
                {
                    AddModuleLibs(depModule);
                }
            }
        }

        AddModuleLibs(module);
        return libs.Distinct().ToList();
    }

    private List<string> CollectModuleLibraries(ModuleRules module)
    {
        var libs = new List<string>();
        var visited = new HashSet<string>();

        void AddModuleLibs(ModuleRules mod, bool includePrivate)
        {
            if (visited.Contains(mod.Name))
                return;
            visited.Add(mod.Name);

            libs.AddRange(mod.PublicLibraries);
            if (includePrivate)
            {
                libs.AddRange(mod.PrivateLibraries);
            }

            foreach (var depName in mod.PublicDependencies.Concat(mod.PrivateDependencies))
            {
                if (_moduleDict.TryGetValue(depName, out var depModule))
                {
                    AddModuleLibs(depModule, false);
                }
            }
        }

        AddModuleLibs(module, true);
        return libs.Distinct().ToList();
    }

    private List<string> CollectAdditionalLinkerFlags(ModuleRules module)
    {
        var flags = new List<string>();
        var visited = new HashSet<string>();

        void AddModuleFlags(ModuleRules mod, bool includePrivate)
        {
            if (visited.Contains(mod.Name))
                return;
            visited.Add(mod.Name);

            if (includePrivate)
            {
                flags.AddRange(mod.AdditionalLinkerFlags);
            }

            foreach (var depName in mod.PublicDependencies.Concat(mod.PrivateDependencies))
            {
                if (_moduleDict.TryGetValue(depName, out var depModule))
                {
                    AddModuleFlags(depModule, false);
                }
            }
        }

        AddModuleFlags(module, true);
        return flags.Distinct().ToList();
    }

    private List<string> CollectModuleDependencyLibraries(ModuleRules module, string config, string visualStudioPlatform)
    {
        var dependencyNames = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddDependency(ModuleRules owner)
        {
            foreach (var depName in owner.PublicDependencies.Concat(owner.PrivateDependencies).Distinct())
            {
                if (!visited.Add(depName))
                {
                    continue;
                }

                if (!_moduleDict.TryGetValue(depName, out var depModule) || depModule.IsCSharpProject)
                {
                    continue;
                }

                if (HasNativeSourceFiles(depModule))
                {
                    dependencyNames.Add(depName);
                }

                AddDependency(depModule);
            }
        }

        AddDependency(module);

        return dependencyNames
            .Select(depName => $"{GetProjectOutputDirectory(config, visualStudioPlatform)}{depName}.lib")
            .ToList();
    }

    private bool HasNativeSourceFiles(ModuleRules module)
    {
        var sourceDir = Path.Combine(_projectRoot, module.SourceDirectory ?? $"Source/{module.Name}");
        if (!Directory.Exists(sourceDir))
        {
            return false;
        }

        return Directory.EnumerateFiles(sourceDir, "*.cpp", SearchOption.AllDirectories).Any() ||
               Directory.EnumerateFiles(sourceDir, "*.c", SearchOption.AllDirectories).Any();
    }

    private static string NormalizeVisualStudioLibraryName(string library)
    {
        if (string.IsNullOrWhiteSpace(library) || library.Contains('%'))
        {
            return library;
        }

        var extension = Path.GetExtension(library);
        return string.IsNullOrEmpty(extension) ? $"{library}.lib" : library;
    }

    private async Task GenerateVcxprojFiltersAsync(
        ModuleRules module,
        string filtersPath,
        CancellationToken ct)
    {
        var sourceDir = Path.Combine(_projectRoot, module.SourceDirectory ?? $"Source/{module.Name}");

        var sourceFiles = new List<string>();
        var headerFiles = new List<string>();
        var uiFiles = new List<string>();
        var resourceFiles = new List<string>();

        if (Directory.Exists(sourceDir))
        {
            sourceFiles.AddRange(Directory.GetFiles(sourceDir, "*.cpp", SearchOption.AllDirectories));
            sourceFiles.AddRange(Directory.GetFiles(sourceDir, "*.c", SearchOption.AllDirectories));
            headerFiles.AddRange(Directory.GetFiles(sourceDir, "*.h", SearchOption.AllDirectories));
            headerFiles.AddRange(Directory.GetFiles(sourceDir, "*.hpp", SearchOption.AllDirectories));

            if (module.IsQtProject)
            {
                uiFiles.AddRange(Directory.GetFiles(sourceDir, "*.ui", SearchOption.AllDirectories));
                resourceFiles.AddRange(Directory.GetFiles(sourceDir, "*.qrc", SearchOption.AllDirectories));
            }
        }

        var filters = new HashSet<string>();

        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine("<Project ToolsVersion=\"4.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");

        // Collect unique filter paths
        var allFiles = sourceFiles.Concat(headerFiles).Concat(uiFiles).Concat(resourceFiles);
        foreach (var file in allFiles)
        {
            var filterPath = GetVisualStudioFilterPath(sourceDir, file);
            if (!string.IsNullOrEmpty(filterPath))
            {
                var parts = filterPath.Split('\\');
                var current = "";
                foreach (var part in parts)
                {
                    current = string.IsNullOrEmpty(current) ? part : $"{current}\\{part}";
                    filters.Add(current);
                }
            }
        }

        // Write filters
        sb.AppendLine("  <ItemGroup>");
        foreach (var filter in filters.OrderBy(f => f))
        {
            var filterGuid = GenerateGuid(filter);
            sb.AppendLine($"    <Filter Include=\"{EscapeXmlAttribute(filter)}\">");
            sb.AppendLine($"      <UniqueIdentifier>{{{filterGuid}}}</UniqueIdentifier>");
            sb.AppendLine("    </Filter>");
        }
        sb.AppendLine("  </ItemGroup>");

        // Source files with filters
        sb.AppendLine("  <ItemGroup>");
        foreach (var source in sourceFiles)
        {
            var relativePath = Path.GetRelativePath(Path.GetDirectoryName(filtersPath)!, source);
            var filterPath = GetVisualStudioFilterPath(sourceDir, source);

            sb.AppendLine($"    <ClCompile Include=\"{EscapeXmlAttribute(relativePath)}\">");
            if (!string.IsNullOrEmpty(filterPath))
            {
                sb.AppendLine($"      <Filter>{EscapeXmlAttribute(filterPath)}</Filter>");
            }
            sb.AppendLine("    </ClCompile>");
        }
        sb.AppendLine("  </ItemGroup>");

        // Header files with filters
        sb.AppendLine("  <ItemGroup>");
        foreach (var header in headerFiles)
        {
            var relativePath = Path.GetRelativePath(Path.GetDirectoryName(filtersPath)!, header);
            var filterPath = GetVisualStudioFilterPath(sourceDir, header);

            sb.AppendLine($"    <ClInclude Include=\"{EscapeXmlAttribute(relativePath)}\">");
            if (!string.IsNullOrEmpty(filterPath))
            {
                sb.AppendLine($"      <Filter>{EscapeXmlAttribute(filterPath)}</Filter>");
            }
            sb.AppendLine("    </ClInclude>");
        }
        sb.AppendLine("  </ItemGroup>");

        // Qt UI files
        if (uiFiles.Count > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var ui in uiFiles)
            {
                var relativePath = Path.GetRelativePath(Path.GetDirectoryName(filtersPath)!, ui);
                var filterPath = GetVisualStudioFilterPath(sourceDir, ui);

                sb.AppendLine($"    <QtUic Include=\"{EscapeXmlAttribute(relativePath)}\">");
                if (!string.IsNullOrEmpty(filterPath))
                {
                    sb.AppendLine($"      <Filter>{EscapeXmlAttribute(filterPath)}</Filter>");
                }
                sb.AppendLine("    </QtUic>");
            }
            sb.AppendLine("  </ItemGroup>");
        }

        // Qt Resource files
        if (resourceFiles.Count > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var qrc in resourceFiles)
            {
                var relativePath = Path.GetRelativePath(Path.GetDirectoryName(filtersPath)!, qrc);
                var filterPath = GetVisualStudioFilterPath(sourceDir, qrc);

                sb.AppendLine($"    <QtRcc Include=\"{EscapeXmlAttribute(relativePath)}\">");
                if (!string.IsNullOrEmpty(filterPath))
                {
                    sb.AppendLine($"      <Filter>{EscapeXmlAttribute(filterPath)}</Filter>");
                }
                sb.AppendLine("    </QtRcc>");
            }
            sb.AppendLine("  </ItemGroup>");
        }

        sb.AppendLine("</Project>");

        await File.WriteAllTextAsync(filtersPath, sb.ToString(), ct);
    }

    public static string? GetVisualStudioFilterPath(string moduleSourceRoot, string filePath)
    {
        var relativePath = Path.GetRelativePath(moduleSourceRoot, filePath);
        var directory = Path.GetDirectoryName(relativePath);
        if (string.IsNullOrEmpty(directory))
        {
            return null;
        }

        return directory.Replace('/', '\\');
    }

    private async Task GenerateVcxprojUserAsync(
        ModuleRules module,
        string userPath,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine("<Project ToolsVersion=\"Current\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");

        foreach (var config in ProjectConfigurations)
        {
            foreach (var platform in ProjectPlatforms)
            {
                sb.AppendLine($"  <PropertyGroup Condition=\"'$(Configuration)|$(Platform)'=='{config}|{platform}'\">");
                sb.AppendLine($"    <LocalDebuggerWorkingDirectory>$(SolutionDir)</LocalDebuggerWorkingDirectory>");
                sb.AppendLine("    <DebuggerFlavor>WindowsLocalDebugger</DebuggerFlavor>");

                // Add Qt DLL path to debugger environment
                if (module.IsQtProject)
                {
                    var qtPath = module.QtPath ?? GetDefaultQtPath(module.QtVersion);
                    sb.AppendLine($"    <LocalDebuggerEnvironment>PATH={EscapeXmlAttribute(Path.Combine(qtPath, "bin"))};%PATH%</LocalDebuggerEnvironment>");
                }

                sb.AppendLine("  </PropertyGroup>");
            }
        }

        sb.AppendLine("</Project>");

        await File.WriteAllTextAsync(userPath, sb.ToString(), ct);
    }

    #endregion
}
