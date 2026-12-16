// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Tests for Visual Studio project generation decisions.
/// </summary>
public class VisualStudioGeneratorTests
{
    [Fact]
    public void ConfigurationType_DefaultDependencyModule_IsStaticLibrary()
    {
        // Arrange
        var module = new TestModule(CreateTestContext());

        // Act
        var configType = VisualStudioGenerator.GetVisualStudioConfigurationType(
            module,
            TargetType.SharedLibrary,
            isMainModule: false);

        // Assert
        configType.Should().Be("StaticLibrary");
    }

    [Fact]
    public void ConfigurationType_SharedModuleOutput_IsDynamicLibrary()
    {
        // Arrange
        var module = new TestModule(CreateTestContext())
        {
            GeneratedOutputType = ModuleOutputType.SharedLibrary
        };

        // Act
        var configType = VisualStudioGenerator.GetVisualStudioConfigurationType(
            module,
            TargetType.StaticLibrary,
            isMainModule: false);

        // Assert
        configType.Should().Be("DynamicLibrary");
    }

    [Fact]
    public void ConfigurationType_StaticModuleOutput_OverridesMainTargetType()
    {
        // Arrange
        var module = new TestModule(CreateTestContext())
        {
            GeneratedOutputType = ModuleOutputType.StaticLibrary
        };

        // Act
        var configType = VisualStudioGenerator.GetVisualStudioConfigurationType(
            module,
            TargetType.SharedLibrary,
            isMainModule: true);

        // Assert
        configType.Should().Be("StaticLibrary");
    }

    [Fact]
    public void ConfigurationType_DefaultMainModule_UsesTargetType()
    {
        // Arrange
        var module = new TestModule(CreateTestContext());

        // Act
        var configType = VisualStudioGenerator.GetVisualStudioConfigurationType(
            module,
            TargetType.SharedLibrary,
            isMainModule: true);

        // Assert
        configType.Should().Be("DynamicLibrary");
    }

    [Fact]
    public void MainModule_RuntimeDependency_IsNotMainModule()
    {
        // Arrange
        var context = CreateTestContext();
        var rendererCore = new TestModule(context);
        var rendererVulkan = new RuntimeRendererModule(context);
        rendererCore.RuntimeDependencies.Add("RuntimeRendererModule");
        rendererVulkan.PublicDependencies.Add("TestModule");

        var target = new TestTarget(context)
        {
            Type = TargetType.Executable
        };
        target.ExtraModules.Add("TestModule");

        // Act
        var isMainModule = VisualStudioGenerator.IsVisualStudioMainModule(
            rendererVulkan,
            target,
            new ModuleRules[] { rendererCore, rendererVulkan });

        // Assert
        isMainModule.Should().BeFalse();
    }

    [Fact]
    public void MainModule_TargetRuntimeDependency_IsNotMainModule()
    {
        // Arrange
        var context = CreateTestContext();
        var module = new RuntimeRendererModule(context);
        module.PublicDependencies.Add("TestModule");

        var target = new TestTarget(context)
        {
            Type = TargetType.Executable
        };
        target.RuntimeDependencies.Add("RuntimeRendererModule");

        // Act
        var isMainModule = VisualStudioGenerator.IsVisualStudioMainModule(
            module,
            target,
            new ModuleRules[] { module });

        // Assert
        isMainModule.Should().BeFalse();
    }

    [Fact]
    public void FilterPath_SourceFile_UsesPathRelativeToModuleSourceRoot()
    {
        // Arrange
        var projectRoot = Path.GetFullPath(Path.Combine("test", "project"));
        var moduleSourceRoot = Path.Combine(projectRoot, "Code", "Engine", "RendererCore");
        var filePath = Path.Combine(projectRoot, "Code", "Engine", "RendererCore", "Pipeline", "Implementation", "RenderPipeline.cpp");

        // Act
        var filterPath = VisualStudioGenerator.GetVisualStudioFilterPath(moduleSourceRoot, filePath);

        // Assert
        filterPath.Should().Be("Pipeline\\Implementation");
    }

    [Fact]
    public void FilterPath_RootFile_HasNoVirtualFolder()
    {
        // Arrange
        var moduleSourceRoot = Path.GetFullPath(Path.Combine("test", "project", "Code", "Engine", "RendererCore"));
        var filePath = Path.Combine(moduleSourceRoot, "RendererCorePCH.cpp");

        // Act
        var filterPath = VisualStudioGenerator.GetVisualStudioFilterPath(moduleSourceRoot, filePath);

        // Assert
        filterPath.Should().BeNull();
    }

    [Fact]
    public void ProjectName_ModuleSuffix_IsRemoved()
    {
        // Act
        var projectName = VisualStudioGenerator.GetVisualStudioProjectName("FoundationModule");

        // Assert
        projectName.Should().Be("Foundation");
    }

    [Fact]
    public void ProjectName_NameWithoutModuleSuffix_IsUnchanged()
    {
        // Act
        var projectName = VisualStudioGenerator.GetVisualStudioProjectName("Foundation");

        // Assert
        projectName.Should().Be("Foundation");
    }

    [Fact]
    public void SolutionFolderPath_EngineRuleFile_UsesRuleFileDirectory()
    {
        // Arrange
        var projectRoot = Path.GetFullPath(Path.Combine("test", "project"));
        var ruleFilePath = Path.Combine(projectRoot, "Code", "Engine", "RendererCore", "renderercore.module.cs");

        // Act
        var folderPath = VisualStudioGenerator.GetVisualStudioSolutionFolderPath(projectRoot, ruleFilePath);

        // Assert
        folderPath.Should().Be("Code\\Engine\\RendererCore");
    }

    [Fact]
    public void SolutionFolderPath_ThirdPartyWrapperRuleFile_IgnoresExternalSourceDirectory()
    {
        // Arrange
        var projectRoot = Path.GetFullPath(Path.Combine("test", "project"));
        var ruleFilePath = Path.Combine(projectRoot, "Code", "ThirdParty", "DXC", "dxc.module.cs");

        // Act
        var folderPath = VisualStudioGenerator.GetVisualStudioSolutionFolderPath(projectRoot, ruleFilePath);

        // Assert
        folderPath.Should().Be("Code\\ThirdParty\\DXC");
    }

    [Fact]
    public void SolutionFolderPath_RootRuleFile_HasNoVirtualFolder()
    {
        // Arrange
        var projectRoot = Path.GetFullPath(Path.Combine("test", "project"));
        var ruleFilePath = Path.Combine(projectRoot, "root.module.cs");

        // Act
        var folderPath = VisualStudioGenerator.GetVisualStudioSolutionFolderPath(projectRoot, ruleFilePath);

        // Assert
        folderPath.Should().BeNull();
    }

    [Fact]
    public void CSharpProject_DefaultModule_TargetsNet10()
    {
        // Arrange
        var module = new TestModule(CreateTestContext()) { Language = ModuleLanguage.CSharp };

        // Act
        var targetFramework = VisualStudioGenerator.GetTargetFrameworkMoniker(module.TargetFramework);

        // Assert
        targetFramework.Should().Be("net10.0");
        VisualStudioGenerator.GetLangVersion(module.CSharpVersion).Should().Be("latest");
    }

    [Theory]
    [InlineData(DotNetFramework.Net60, "net6.0")]
    [InlineData(DotNetFramework.Net70, "net7.0")]
    [InlineData(DotNetFramework.Net80, "net8.0")]
    [InlineData(DotNetFramework.Net90, "net9.0")]
    [InlineData(DotNetFramework.Net100, "net10.0")]
    [InlineData(DotNetFramework.NetStandard20, "netstandard2.0")]
    [InlineData(DotNetFramework.NetStandard21, "netstandard2.1")]
    public void CSharpProject_SelectedFramework_IsKept(DotNetFramework framework, string expected)
    {
        VisualStudioGenerator.GetTargetFrameworkMoniker(framework).Should().Be(expected);
    }

    [Fact]
    public void CSharpProject_EveryFramework_HasItsOwnMoniker()
    {
        // A framework added to the enum without a mapping would silently build against the default.
        var monikers = Enum.GetValues<DotNetFramework>().Select(VisualStudioGenerator.GetTargetFrameworkMoniker).ToList();

        monikers.Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(CSharpVersion.CSharp12, "12.0")]
    [InlineData(CSharpVersion.CSharp14, "14.0")]
    [InlineData(CSharpVersion.Latest, "latest")]
    public void CSharpProject_SelectedLanguageVersion_IsKept(CSharpVersion version, string expected)
    {
        VisualStudioGenerator.GetLangVersion(version).Should().Be(expected);
    }

    [Fact]
    public void WorkspaceConfigurationName_CombinesTargetAndConfiguration()
    {
        // Arrange
        var target = new PlasmaTestTarget(CreateTestContext());

        // Act
        var configurationName = VisualStudioGenerator.GetWorkspaceConfigurationName(
            target,
            BuildConfiguration.Development);

        // Assert
        configurationName.Should().Be("PlasmaTest-Development");
    }

    [Fact]
    public async Task GenerateWorkspace_IncludesPlasmaBuildRuleFiles()
    {
        // Arrange
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(projectRoot);

        try
        {
            var moduleDir = Path.Combine(projectRoot, "Code", "Engine", "TestModule");
            var targetDir = Path.Combine(projectRoot, "Code", "Targets");
            Directory.CreateDirectory(moduleDir);
            Directory.CreateDirectory(targetDir);

            var moduleRuleFile = Path.Combine(moduleDir, "Test.module.cs");
            var targetRuleFile = Path.Combine(targetDir, "PlasmaTest.target.cs");
            var workspaceRuleFile = Path.Combine(projectRoot, "PlasmaEngine.workspace.cs");
            var helperRuleFile = Path.Combine(projectRoot, "PlasmaHelpers.pb.cs");

            await File.WriteAllTextAsync(Path.Combine(moduleDir, "Test.cpp"), "void Test() {}\n");
            await File.WriteAllTextAsync(Path.Combine(moduleDir, "Test.h"), "void Test();\n");
            await File.WriteAllTextAsync(moduleRuleFile, "public class TestModule {}\n");
            await File.WriteAllTextAsync(targetRuleFile, "public class PlasmaTestTarget {}\n");
            await File.WriteAllTextAsync(workspaceRuleFile, "public class PlasmaEngineWorkspace {}\n");
            await File.WriteAllTextAsync(helperRuleFile, "public static class PlasmaHelpers {}\n");

            var context = CreateTestContext(projectRoot);
            var module = new TestModule(context)
            {
                SourceDirectory = Path.Combine("Code", "Engine", "TestModule"),
                RuleFilePath = moduleRuleFile
            };
            var target = new PlasmaTestTarget(context);
            var workspace = new PlasmaEngineWorkspace(context);
            var compiledRules = new CompiledRules(
                typeof(VisualStudioGeneratorTests).Assembly,
                [moduleRuleFile],
                [targetRuleFile],
                [workspaceRuleFile],
                [helperRuleFile],
                new Dictionary<string, string>());
            var generator = new VisualStudioGenerator(
                projectRoot,
                VisualStudioGenerator.VisualStudioVersion.VS2026,
                "$(PlasmaBuildCommand)");

            // Act
            await generator.GenerateAsync(
                compiledRules,
                context,
                workspace,
                [target],
                [module],
                new Dictionary<string, IReadOnlyList<ModuleRules>> { [target.Name] = [module] });

            // Assert
            var projectPath = Path.Combine(projectRoot, "Intermediate", "ProjectFiles", "PlasmaEngine", "PlasmaEngine.vcxproj");
            var solutionPath = Path.Combine(projectRoot, "PlasmaEngine.slnx");
            var filtersPath = projectPath + ".filters";
            var projectContent = await File.ReadAllTextAsync(projectPath);
            var solutionContent = await File.ReadAllTextAsync(solutionPath);
            var filtersContent = await File.ReadAllTextAsync(filtersPath);
            var buildActionProjects = Directory.GetFiles(
                Path.Combine(projectRoot, "Intermediate", "ProjectFiles"),
                "*_Build.vcxproj",
                SearchOption.AllDirectories);

            projectContent.Should().Contain("<None Include=\"").And.Contain("PlasmaEngine.workspace.cs");
            projectContent.Should().Contain("PlasmaHelpers.pb.cs");
            projectContent.Should().Contain("PlasmaTest.target.cs");
            projectContent.Should().Contain("Test.module.cs");

            solutionContent.IndexOf("<Platform Name=\"Windows-x64\"", StringComparison.Ordinal)
                .Should().BeLessThan(
                    solutionContent.IndexOf("<Platform Name=\"Android-ARM64\"", StringComparison.Ordinal));
            solutionContent.Should().Contain(
                "<BuildType Solution=\"PlasmaTest-Development|Windows-x64\" Project=\"PlasmaTest-Development-Windows-x64\" />");
            solutionContent.Should().Contain(
                "<Platform Solution=\"PlasmaTest-Development|Windows-x64\" Project=\"x64\" />");
            solutionContent.Should().Contain("<Build Project=\"false\" />");
            solutionContent.Should().NotContain(" Id=\"");
            solutionContent.Should().Contain("<Folder Name=\"/Project/\">");
            solutionContent.Should().Contain("<Folder Name=\"/Launcher/\" />");
            solutionContent.Should().Contain("<Folder Name=\"/Launcher/Windows/\">");
            solutionContent.Should().Contain("<Folder Name=\"/Launcher/Android/\">");
            solutionContent.IndexOf("<Folder Name=\"/Project/\">", StringComparison.Ordinal)
                .Should().BeLessThan(
                    solutionContent.IndexOf(
                        "<Project Path=\"Intermediate/ProjectFiles/PlasmaEngine/PlasmaEngine.vcxproj\">",
                        StringComparison.Ordinal));
            projectContent.Should().Contain(
                "<ProjectConfiguration Include=\"PlasmaTest-Development-Windows-x64|x64\">");
            projectContent.Should().NotContain("<PlatformToolset>");

            filtersContent.Should().Contain("<None Include=\"").And.Contain("Code\\Targets");
            filtersContent.Should().Contain("Code\\Engine\\TestModule");
            buildActionProjects.Should().NotBeEmpty();
            foreach (var buildActionProject in buildActionProjects)
            {
                var buildActionContent = await File.ReadAllTextAsync(buildActionProject);
                buildActionContent.Should().Contain(
                    "<DisableFastUpToDateCheck>true</DisableFastUpToDateCheck>");
                buildActionContent.Should().Contain("<PlasmaBuildIntegrationVersion>1</PlasmaBuildIntegrationVersion>");
                buildActionContent.Should().Contain("<PlasmaBuildProjectRole>Launcher</PlasmaBuildProjectRole>");
                buildActionContent.Should().Contain("<PlasmaBuildTarget>PlasmaTest</PlasmaBuildTarget>");
                buildActionContent.Should().Contain("<PlasmaBuildOutput>$(SolutionDir)Binaries\\");
                buildActionContent.Should().NotContain("NoVCDefaultBuildUpToDateCheckProvider");
                buildActionContent.Should().Contain("'$(PLASMA_BUILD_DIR)' != ''");
                buildActionContent.Should().Contain(
                    "$(SolutionDir)Data\\Tools\\PlasmaBuild\\plasmabuild.exe");
                buildActionContent.Should().Contain("$(PlasmaBuildCommand) build");
                buildActionContent.Should().MatchRegex(
                    "<ProjectConfiguration Include=\\\"Development\\|(x64|ARM64)\\\">");
                buildActionContent.Should().NotContain("<PlatformToolset>");
            }

            var windowsBuildActionProject = buildActionProjects.Single(path =>
                Path.GetFileName(path).Contains("Windows-x64", StringComparison.OrdinalIgnoreCase));
            var windowsBuildActionUser = await File.ReadAllTextAsync(windowsBuildActionProject + ".user");
            windowsBuildActionUser.Should().Contain(
                "<LocalDebuggerCommand>$(SolutionDir)Binaries\\Windows_Development\\PlasmaTest.exe</LocalDebuggerCommand>");
            windowsBuildActionUser.Should().Contain("<DebuggerFlavor>WindowsLocalDebugger</DebuggerFlavor>");

            // A non-default architecture builds into its own folder, and the launcher points there.
            var armBuildActionProject = buildActionProjects.Single(path =>
                Path.GetFileName(path).Contains("Windows-ARM64", StringComparison.OrdinalIgnoreCase));
            (await File.ReadAllTextAsync(armBuildActionProject)).Should().Contain(
                "<PlasmaBuildOutput>$(SolutionDir)Binaries\\Windows_ARM64_Development\\PlasmaTest.exe</PlasmaBuildOutput>");
            (await File.ReadAllTextAsync(armBuildActionProject + ".user")).Should().Contain(
                "<LocalDebuggerCommand>$(SolutionDir)Binaries\\Windows_ARM64_Development\\PlasmaTest.exe</LocalDebuggerCommand>");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateWorkspace_RuntimeSubTargetsDelegateFreshnessToPlasmaBuild()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(projectRoot);

        try
        {
            var context = CreateTestContext(projectRoot);
            var parent = new PlasmaTestTarget(context);
            var runtime = new TestTarget(context);
            parent.SupportedPlatforms.Clear();
            parent.SupportedPlatforms.Add(TargetPlatform.Windows);
            runtime.SupportedPlatforms.Clear();
            runtime.SupportedPlatforms.Add(TargetPlatform.Windows);
            parent.RuntimeTargets.Add(runtime.Name);

            var parentModule = new TestModule(context) { SourceDirectory = "Source/Parent" };
            var runtimeModule = new RuntimeRendererModule(context) { SourceDirectory = "Source/Runtime" };
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Parent"));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Runtime"));
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Source", "Parent", "Parent.cpp"), "void Parent() {}\n");
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Source", "Runtime", "Runtime.cpp"), "void Runtime() {}\n");

            var workspace = new PlasmaEngineWorkspace(context);
            var compiledRules = new CompiledRules(
                typeof(VisualStudioGeneratorTests).Assembly,
                [],
                [],
                [],
                [],
                new Dictionary<string, string>());
            var generator = new VisualStudioGenerator(
                projectRoot,
                VisualStudioGenerator.VisualStudioVersion.VS2026,
                "\"C:\\Program Files\\PlasmaBuild\\plasmabuild.exe\"");

            await generator.GenerateAsync(
                compiledRules,
                context,
                workspace,
                [parent, runtime],
                [parentModule, runtimeModule],
                new Dictionary<string, IReadOnlyList<ModuleRules>>
                {
                    [parent.Name] = [parentModule, runtimeModule],
                    [runtime.Name] = [runtimeModule]
                });

            TargetDependencyResolver.ResolveBuildOrder(parent, [parent, runtime])
                .Select(target => target.Name)
                .Should().Equal(runtime.Name, parent.Name);

            foreach (var target in new TargetRules[] { parent, runtime })
            {
                var projectName = $"{target.Name}_Windows-x64_Build";
                var projectPath = Path.Combine(
                    projectRoot,
                    "Intermediate",
                    "ProjectFiles",
                    projectName,
                    $"{projectName}.vcxproj");
                var content = await File.ReadAllTextAsync(projectPath);
                content.Should().Contain(
                    $"&quot;C:\\Program Files\\PlasmaBuild\\plasmabuild.exe&quot; build {target.Name}");
                content.Should().Contain(
                    "<DisableFastUpToDateCheck>true</DisableFastUpToDateCheck>");
                content.Should().NotContain("NoVCDefaultBuildUpToDateCheckProvider");
            }
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateWorkspace_AndroidApplicationUsesAndroidProjectAndDeployMapping()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(projectRoot);

        try
        {
            var context = CreateTestContext(projectRoot);
            var target = new AndroidAppTarget(context);
            var module = new TestModule(context) { SourceDirectory = "Source/AndroidApp" };
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "AndroidApp"));
            await File.WriteAllTextAsync(
                Path.Combine(projectRoot, "Source", "AndroidApp", "Main.cpp"),
                "void Main() {}\n");

            var generator = new VisualStudioGenerator(
                projectRoot,
                VisualStudioGenerator.VisualStudioVersion.VS2026,
                "$(PlasmaBuildCommand)");
            var compiledRules = new CompiledRules(
                typeof(VisualStudioGeneratorTests).Assembly,
                [],
                [],
                [],
                [],
                new Dictionary<string, string>());

            await generator.GenerateAsync(
                compiledRules,
                context,
                new PlasmaEngineWorkspace(context),
                [target],
                [module],
                new Dictionary<string, IReadOnlyList<ModuleRules>> { [target.Name] = [module] });

            var actionProjectName = "AndroidApp_Android-ARM64_Build";
            var actionProjectPath = Path.Combine(
                projectRoot,
                "Intermediate",
                "ProjectFiles",
                actionProjectName,
                $"{actionProjectName}.vcxproj");
            var actionProject = await File.ReadAllTextAsync(actionProjectPath);
            var actionProjectUser = await File.ReadAllTextAsync(actionProjectPath + ".user");
            var solution = await File.ReadAllTextAsync(Path.Combine(projectRoot, "PlasmaEngine.slnx"));

            actionProject.Should().Contain("<ProjectConfiguration Include=\"Development|ARM64\">");
            actionProject.Should().Contain("<Keyword>Android</Keyword>");
            actionProject.Should().Contain("<ApplicationType>Android</ApplicationType>");
            actionProject.Should().Contain("<ApplicationTypeRevision>3.0</ApplicationTypeRevision>");
            actionProject.Should().Contain("<PlasmaBuildTargetPlatform>Android</PlasmaBuildTargetPlatform>");
            actionProject.Should().Contain("<PlasmaBuildTargetArchitecture>ARM64</PlasmaBuildTargetArchitecture>");
            actionProject.Should().Contain("<PlasmaBuildSolutionPlatform>Android-ARM64</PlasmaBuildSolutionPlatform>");
            actionProject.Should().Contain("<PlasmaBuildDeployWithVisualStudio>true</PlasmaBuildDeployWithVisualStudio>");
            actionProject.Should().NotContain("$(PlasmaBuildCommand) deploy");
            actionProject.Should().Contain(
                $"<PackagePath>{Path.Combine(projectRoot, "Binaries\\Android_Development\\AndroidApp.apk")}</PackagePath>");
            actionProject.Should().Contain("<DebuggerFlavor>AndroidDebugger</DebuggerFlavor>");
            actionProjectUser.Should().Contain("<DebuggerFlavor>AndroidDebugger</DebuggerFlavor>");
            actionProjectUser.Should().Contain("<DebuggerType>NativeOnly</DebuggerType>");
            actionProjectUser.Should().Contain(
                $"<PackagePath>{Path.Combine(projectRoot, "Binaries\\Android_Development\\AndroidApp.apk")}</PackagePath>");
            solution.Should().Contain(
                "<Platform Solution=\"AndroidApp-Development|Android-ARM64\" Project=\"ARM64\" />");
            solution.Should().Contain(
                "<Deploy Solution=\"AndroidApp-Development|Android-ARM64\" />");
            Directory.GetFiles(
                    Path.Combine(projectRoot, "Intermediate", "ProjectFiles"),
                    "*_Deploy.vcxproj",
                    SearchOption.AllDirectories)
                .Should().BeEmpty();

            var classicGenerator = new VisualStudioGenerator(
                projectRoot,
                VisualStudioGenerator.VisualStudioVersion.VS2022,
                "$(PlasmaBuildCommand)");
            await classicGenerator.GenerateAsync(
                compiledRules,
                context,
                new PlasmaEngineWorkspace(context),
                [target],
                [module],
                new Dictionary<string, IReadOnlyList<ModuleRules>> { [target.Name] = [module] });
            var classicSolution = await File.ReadAllTextAsync(Path.Combine(projectRoot, "PlasmaEngine.sln"));

            classicSolution.Should().Contain(
                "Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"Project\", \"Project\"");
            classicSolution.Should().Contain(
                "Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"Launcher\", \"Launcher\"");
            classicSolution.Should().Contain(
                "Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"Android\", \"Android\"");
            classicSolution.Should().Contain("GlobalSection(NestedProjects) = preSolution");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateAsync_WebAssemblyTarget_RunsThroughPlasmaBuildOnF5()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "WebApp"));
        try
        {
            var context = CreateTestContext(projectRoot);
            var target = new WebAppTarget(context);
            var module = new TestModule(context) { SourceDirectory = "Source/WebApp" };
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Source", "WebApp", "Main.cpp"), "int main() { return 0; }\n");

            var generator = new VisualStudioGenerator(projectRoot, VisualStudioGenerator.VisualStudioVersion.VS2026, "$(PlasmaBuildCommand)");
            var compiledRules = new CompiledRules(typeof(VisualStudioGeneratorTests).Assembly, [], [], [], [], new Dictionary<string, string>());
            await generator.GenerateAsync(
                compiledRules,
                context,
                new PlasmaEngineWorkspace(context),
                [target],
                [module],
                new Dictionary<string, IReadOnlyList<ModuleRules>> { [target.Name] = [module] });

            var actionProjectName = "WebApp_WebAssembly-Wasm32_Build";
            var actionProjectPath = Path.Combine(projectRoot, "Intermediate", "ProjectFiles", actionProjectName, $"{actionProjectName}.vcxproj");
            var actionProject = await File.ReadAllTextAsync(actionProjectPath);
            var actionProjectUser = await File.ReadAllTextAsync(actionProjectPath + ".user");

            actionProject.Should().Contain("<PlasmaBuildTargetPlatform>WebAssembly</PlasmaBuildTargetPlatform>");
            actionProject.Should().Contain("<PlasmaBuildTargetArchitecture>Wasm32</PlasmaBuildTargetArchitecture>");
            actionProject.Should().Contain("--platform WebAssembly --arch Wasm32");
            actionProjectUser.Should().Contain("run WebApp -c Development --platform WebAssembly --arch Wasm32");
            (await File.ReadAllTextAsync(Path.Combine(projectRoot, "PlasmaEngine.slnx"))).Should().Contain("WebAssembly-Wasm32");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateTarget_DefinitionsMatchTheBuild()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Parity", "Public"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Source", "Parity", "Parity.cpp"), "void Parity() {}\n");
            var context = CreateTestContext(projectRoot);
            var module = new DefinitionParityModule(context);
            var target = new DefinitionParityTarget(context);
            var compiledRules = new CompiledRules(
                typeof(VisualStudioGeneratorTests).Assembly,
                [],
                [],
                [],
                [],
                new Dictionary<string, string>());
            var generator = new VisualStudioGenerator(projectRoot, VisualStudioGenerator.VisualStudioVersion.VS2022);

            await generator.GenerateAsync(compiledRules, context, target, [module]);

            var project = await File.ReadAllTextAsync(Path.Combine(
                projectRoot, "Intermediate", "ProjectFiles", "DefinitionParity", "DefinitionParity.vcxproj"));
            var developmentGroup = project[project.IndexOf("<ItemDefinitionGroup Condition=\"'$(Configuration)|$(Platform)'=='Development|x64'\">", StringComparison.Ordinal)..];
            developmentGroup = developmentGroup[..developmentGroup.IndexOf("</ItemDefinitionGroup>", StringComparison.Ordinal)];

            developmentGroup.Should().Contain("PLASMABUILD_DEVELOPMENT=1")
                .And.Contain("PLASMABUILD_WINDOWS=1")
                .And.Contain("PARITY_Development")
                .And.Contain(Path.Combine(projectRoot, "Source/Parity", "Public"));
            project.Should().NotContain("PLASMABUILD_CONFIG_");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateTarget_OffersEveryConfigurationWithTheBuildOutputFoldersAndOptimisation()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Parity", "Public"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Source", "Parity", "Parity.cpp"), "void Parity() {}\n");
            var context = CreateTestContext(projectRoot);
            var compiledRules = new CompiledRules(
                typeof(VisualStudioGeneratorTests).Assembly,
                [],
                [],
                [],
                [],
                new Dictionary<string, string>());
            var generator = new VisualStudioGenerator(projectRoot, VisualStudioGenerator.VisualStudioVersion.VS2022);

            await generator.GenerateAsync(compiledRules, context, new DefinitionParityTarget(context), [new DefinitionParityModule(context)]);

            var project = await File.ReadAllTextAsync(Path.Combine(
                projectRoot, "Intermediate", "ProjectFiles", "DefinitionParity", "DefinitionParity.vcxproj"));
            var solution = await File.ReadAllTextAsync(Path.Combine(projectRoot, "DefinitionParity.sln"));
            foreach (var configuration in Enum.GetNames<BuildConfiguration>())
            {
                project.Should().Contain($"<ProjectConfiguration Include=\"{configuration}|x64\">")
                    .And.Contain($"<OutDir>$(SolutionDir)Binaries\\Windows_{configuration}\\</OutDir>");
                solution.Should().Contain($"{configuration}|ARM64 = {configuration}|ARM64");
            }

            GetItemDefinitionGroup(project, "Development|x64").Should().Contain("<Optimization>MaxSpeed</Optimization>")
                .And.Contain("PLASMABUILD_DEVELOPMENT=1");
            GetItemDefinitionGroup(project, "Release|x64").Should().Contain("<Optimization>MaxSpeed</Optimization>")
                .And.Contain("PLASMABUILD_RELEASE=1")
                .And.Contain("PARITY_Release");
            GetItemDefinitionGroup(project, "Shipping|x64").Should().Contain("<GenerateDebugInformation>true</GenerateDebugInformation>");
            GetItemDefinitionGroup(project, "Debug|x64").Should().Contain("<Optimization>Disabled</Optimization>");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }

        static string GetItemDefinitionGroup(string project, string configuration)
        {
            var group = project[project.IndexOf($"<ItemDefinitionGroup Condition=\"'$(Configuration)|$(Platform)'=='{configuration}'\">", StringComparison.Ordinal)..];
            return group[..group.IndexOf("</ItemDefinitionGroup>", StringComparison.Ordinal)];
        }
    }

    [Fact]
    public async Task GenerateWorkspace_IntelliSenseUsesTheBuildIncludePathsAndDefinitions()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Parity", "Public"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Source", "Parity", "Parity.cpp"), "void Parity() {}\n");
            var context = CreateTestContext(projectRoot);
            var module = new DefinitionParityModule(context);
            var target = new DefinitionParityTarget(context);
            var compiledRules = new CompiledRules(
                typeof(VisualStudioGeneratorTests).Assembly,
                [],
                [],
                [],
                [],
                new Dictionary<string, string>());
            var generator = new VisualStudioGenerator(projectRoot, VisualStudioGenerator.VisualStudioVersion.VS2026);

            await generator.GenerateAsync(
                compiledRules,
                context,
                new PlasmaEngineWorkspace(context),
                [target],
                [module],
                new Dictionary<string, IReadOnlyList<ModuleRules>> { [target.Name] = [module] });

            var project = await File.ReadAllTextAsync(Path.Combine(
                projectRoot, "Intermediate", "ProjectFiles", "PlasmaEngine", "PlasmaEngine.vcxproj"));

            project.Should().Contain("<NMakePreprocessorDefinitions>PLASMABUILD_DEVELOPMENT=1;PLASMABUILD_WINDOWS=1;")
                .And.Contain("<NMakePreprocessorDefinitions>PLASMABUILD_SHIPPING=1;PLASMABUILD_ANDROID=1;")
                .And.Contain("PARITY_Shipping")
                .And.NotContain("PLASMABUILD_CONFIG_");
            project.Should().Contain(Path.Combine(projectRoot, "Source/Parity", "Public") + ";");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateTarget_EscapesXmlSpecialCharactersInDefinitionsPathsAndFlags()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Xml&Escape", "Public"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Source", "Xml&Escape", "Escape.cpp"), "void Escape() {}\n");
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Source", "Xml&Escape", "Public", "Escape.h"), "#pragma once\n");
            var context = CreateTestContext(projectRoot);
            var module = new XmlEscapeModule(context);
            var target = new XmlEscapeTarget(context);
            var generator = new VisualStudioGenerator(projectRoot, VisualStudioGenerator.VisualStudioVersion.VS2022);

            await generator.GenerateAsync(CreateEmptyCompiledRules(), context, target, [module]);

            var projectDirectory = Path.Combine(projectRoot, "Intermediate", "ProjectFiles", "XmlEscape");
            var project = System.Xml.Linq.XDocument.Load(Path.Combine(projectDirectory, "XmlEscape.vcxproj"));
            System.Xml.Linq.XDocument.Load(Path.Combine(projectDirectory, "XmlEscape.vcxproj.filters"));

            var definitions = ElementValues(project, "PreprocessorDefinitions");
            definitions.Should().NotBeEmpty();
            definitions.Should().OnlyContain(value =>
                value.Split(';', StringSplitOptions.None).Contains(XmlEscapeModule.IncludeDefinition) &&
                value.Split(';', StringSplitOptions.None).Contains(XmlEscapeModule.AmpersandDefinition));

            var includeDirectory = Path.Combine(projectRoot, "Source/Xml&Escape", "Public");
            ElementValues(project, "AdditionalIncludeDirectories")
                .Should().OnlyContain(value => value.Split(';', StringSplitOptions.None).Contains(includeDirectory));
            ElementValues(project, "AdditionalOptions")
                .Should().OnlyContain(value => value.StartsWith(XmlEscapeModule.LinkerFlag + " ", StringComparison.Ordinal));
            project.Descendants().Where(element => element.Name.LocalName == "ClCompile")
                .Select(element => (string?)element.Attribute("Include"))
                .Should().Contain(include => include != null && include.EndsWith(Path.Combine("Xml&Escape", "Escape.cpp"), StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateWorkspace_EscapesXmlSpecialCharactersInIntelliSenseDefinitionsAndPaths()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Xml&Escape", "Public"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Source", "Xml&Escape", "Escape.cpp"), "void Escape() {}\n");
            var context = CreateTestContext(projectRoot);
            var module = new XmlEscapeModule(context);
            var target = new XmlEscapeTarget(context);
            var generator = new VisualStudioGenerator(projectRoot, VisualStudioGenerator.VisualStudioVersion.VS2026);

            await generator.GenerateAsync(
                CreateEmptyCompiledRules(),
                context,
                new PlasmaEngineWorkspace(context),
                [target],
                [module],
                new Dictionary<string, IReadOnlyList<ModuleRules>> { [target.Name] = [module] });

            var generatedXml = Directory.EnumerateFiles(projectRoot, "*", SearchOption.AllDirectories)
                .Where(path => path.EndsWith(".vcxproj", StringComparison.Ordinal) ||
                    path.EndsWith(".filters", StringComparison.Ordinal) ||
                    path.EndsWith(".user", StringComparison.Ordinal) ||
                    path.EndsWith(".slnx", StringComparison.Ordinal))
                .ToList();
            generatedXml.Should().NotBeEmpty();
            foreach (var path in generatedXml)
            {
                var load = () => System.Xml.Linq.XDocument.Load(path);
                load.Should().NotThrow($"{path} must be well-formed XML");
            }

            var project = System.Xml.Linq.XDocument.Load(Path.Combine(
                projectRoot, "Intermediate", "ProjectFiles", "PlasmaEngine", "PlasmaEngine.vcxproj"));

            var definitions = ElementValues(project, "NMakePreprocessorDefinitions");
            definitions.Should().NotBeEmpty();
            definitions.Should().OnlyContain(value =>
                value.Split(';', StringSplitOptions.None).Contains(XmlEscapeModule.IncludeDefinition) &&
                value.Split(';', StringSplitOptions.None).Contains(XmlEscapeModule.AmpersandDefinition));

            var includeDirectory = Path.Combine(projectRoot, "Source/Xml&Escape", "Public");
            ElementValues(project, "NMakeIncludeSearchPath")
                .Should().OnlyContain(value => value.Split(';', StringSplitOptions.None).Contains(includeDirectory));
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    private static CompiledRules CreateEmptyCompiledRules() => new(
        typeof(VisualStudioGeneratorTests).Assembly,
        [],
        [],
        [],
        [],
        new Dictionary<string, string>());

    private static List<string> ElementValues(System.Xml.Linq.XDocument document, string localName) =>
        document.Descendants()
            .Where(element => element.Name.LocalName == localName)
            .Select(element => element.Value)
            .ToList();

    private static BuildContext CreateTestContext(string projectRoot = "/test/project") => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Debug,
        ProjectRoot = projectRoot,
        OutputDirectory = Path.Combine(projectRoot, "bin"),
        IntermediateDirectory = Path.Combine(projectRoot, "obj")
    };

    private sealed class TestModule : ModuleRules
    {
        public TestModule(BuildContext context) : base(context) { }
    }

    private sealed class RuntimeRendererModule : ModuleRules
    {
        public RuntimeRendererModule(BuildContext context) : base(context) { }
    }

    private sealed class TestTarget : TargetRules
    {
        public TestTarget(BuildContext context) : base(context) { }
    }

    private sealed class PlasmaTestTarget : TargetRules
    {
        public PlasmaTestTarget(BuildContext context) : base(context) { }
    }

    private sealed class WebAppTarget : TargetRules
    {
        public WebAppTarget(BuildContext context) : base(context)
        {
            SupportedPlatforms.Clear();
            SupportedPlatforms.Add(TargetPlatform.WebAssembly);
            Type = TargetType.Executable;
        }
    }

    private sealed class AndroidAppTarget : TargetRules
    {
        public AndroidAppTarget(BuildContext context) : base(context)
        {
            SupportedPlatforms.Clear();
            SupportedPlatforms.Add(TargetPlatform.Android);

            if (context.Platform == TargetPlatform.Android)
            {
                PostBuildSteps.Add(new BuildStep
                {
                    Description = "Package Android APK AndroidApp",
                    Command = "managed:android-package:AndroidApp",
                    Outputs = { Path.Combine(context.OutputDirectory, "AndroidApp.apk") }
                });
            }
        }
    }

    private sealed class DefinitionParityModule : ModuleRules
    {
        public DefinitionParityModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/Parity";
            PublicDefinitions.Add($"PARITY_{context.Configuration}");
        }
    }

    private sealed class DefinitionParityTarget : TargetRules
    {
        public DefinitionParityTarget(BuildContext context) : base(context)
        {
            ExtraModules.Add(nameof(DefinitionParityModule));
        }
    }

    private sealed class XmlEscapeModule : ModuleRules
    {
        public const string IncludeDefinition = "MY_CONFIG=<MyPlugin/Config.h>";
        public const string AmpersandDefinition = "MY_FLAGS=A&B";
        public const string LinkerFlag = "/MYFLAG:<a&b>";

        public XmlEscapeModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/Xml&Escape";
            PublicDefinitions.Add(IncludeDefinition);
            PublicDefinitions.Add(AmpersandDefinition);
            AdditionalLinkerFlags.Add(LinkerFlag);
        }
    }

    private sealed class XmlEscapeTarget : TargetRules
    {
        public XmlEscapeTarget(BuildContext context) : base(context)
        {
            ExtraModules.Add(nameof(XmlEscapeModule));
        }
    }

    private sealed class PlasmaEngineWorkspace : WorkspaceRules
    {
        public PlasmaEngineWorkspace(BuildContext context) : base(context) { }
    }
}
