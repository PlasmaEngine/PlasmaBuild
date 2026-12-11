// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Tests;

[Collection(PlatformRegistryCollection.Name)]
public sealed class VisualStudioGeneratorPluginPlatformTests : IDisposable
{
    public VisualStudioGeneratorPluginPlatformTests()
    {
        PlatformRegistry.ResetForTesting();
    }

    public void Dispose()
    {
        PlatformRegistry.ResetForTesting();
    }

    [Fact]
    public async Task GenerateWorkspace_PluginPlatform_UsesVendorProjectPlatformAndProperties()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        var moduleDir = Path.Combine(projectRoot, "Source", "ConsoleApp");
        Directory.CreateDirectory(moduleDir);

        var descriptor = new PlatformDescriptor
        {
            Platform = TargetPlatform.FromName("TestConsole"),
            IsSupportedByDefault = false,
            VisualStudioPlatform = "TestConsole.x64",
            ExecutableExtension = ".elf",
            VisualStudioProperties = new Dictionary<string, string>
            {
                ["LayoutDir"] = "{OutputDirectory}Layout\\",
                ["ConsoleConfiguration"] = "{Configuration}"
            }
        };
        descriptor.PluginId = "Test.Console";
        PlatformRegistry.Register(descriptor);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(moduleDir, "Main.cpp"), "int main() { return 0; }\n");
            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = projectRoot,
                OutputDirectory = Path.Combine(projectRoot, "Binaries"),
                IntermediateDirectory = Path.Combine(projectRoot, "Intermediate")
            };
            var module = new ConsoleAppModule(context) { SourceDirectory = Path.Combine("Source", "ConsoleApp") };
            var target = new ConsoleLauncherTarget(context);
            var workspace = new ConsoleWorkspace(context);
            var compiledRules = new CompiledRules(
                typeof(VisualStudioGeneratorPluginPlatformTests).Assembly,
                [],
                [],
                [],
                [],
                new Dictionary<string, string>());

            await new VisualStudioGenerator(projectRoot, VisualStudioGenerator.VisualStudioVersion.VS2022, "plasmabuild")
                .GenerateAsync(
                    compiledRules,
                    context,
                    workspace,
                    [target],
                    [module],
                    new Dictionary<string, IReadOnlyList<ModuleRules>> { [target.Name] = [module] });

            var projectFiles = Path.Combine(projectRoot, "Intermediate", "ProjectFiles");
            var consoleProject = Directory.GetFiles(projectFiles, "*TestConsole-X64_Build.vcxproj", SearchOption.AllDirectories)
                .Should().ContainSingle().Subject;
            var content = await File.ReadAllTextAsync(consoleProject);

            content.Should().Contain("<ProjectConfiguration Include=\"Development|TestConsole.x64\">");
            content.Should().Contain("--platform TestConsole --arch X64");
            content.Should().Contain("<NMakeOutput>$(SolutionDir)Binaries\\TestConsole_Development\\ConsoleLauncher.elf</NMakeOutput>");
            content.Should().Contain("<LayoutDir>$(SolutionDir)Binaries\\TestConsole_Development\\Layout\\</LayoutDir>");
            content.Should().Contain("<ConsoleConfiguration>Shipping</ConsoleConfiguration>");
            content.Should().Contain("<PlasmaBuildDeployWithVisualStudio>true</PlasmaBuildDeployWithVisualStudio>");

            var solution = await File.ReadAllTextAsync(Directory.GetFiles(projectRoot, "*.sln*").Single());
            solution.Should().Contain("TestConsole-X64");
            solution.Should().Contain("ConsoleLauncher-Development|TestConsole-X64.Deploy.0 = Development|TestConsole.x64");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateWorkspace_PluginPlatformWithoutVisualStudioPlatform_UsesX64Launcher()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGeneratorTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "ConsoleApp"));

        var descriptor = new PlatformDescriptor
        {
            Platform = TargetPlatform.FromName("TestConsole"),
            IsSupportedByDefault = false
        };
        PlatformRegistry.RegisterPlugin(
            new LoadedPlatformPlugin
            {
                Manifest = new PlatformPluginManifest { Id = "Test.Console", Version = "1.0.0", PluginApiVersion = "1.0", EntryAssembly = "Test.dll" },
                Directory = projectRoot,
                Assembly = typeof(VisualStudioGeneratorPluginPlatformTests).Assembly,
                Instances = [],
                SDKs = [],
                Deployers = [new NoOpDeployer()]
            },
            [descriptor]);

        try
        {
            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = projectRoot,
                OutputDirectory = Path.Combine(projectRoot, "Binaries"),
                IntermediateDirectory = Path.Combine(projectRoot, "Intermediate")
            };
            var module = new ConsoleAppModule(context) { SourceDirectory = Path.Combine("Source", "ConsoleApp") };
            var target = new ConsoleLauncherTarget(context);

            await new VisualStudioGenerator(projectRoot, VisualStudioGenerator.VisualStudioVersion.VS2022, "plasmabuild")
                .GenerateAsync(
                    new CompiledRules(typeof(VisualStudioGeneratorPluginPlatformTests).Assembly, [], [], [], [], new Dictionary<string, string>()),
                    context,
                    new ConsoleWorkspace(context),
                    [target],
                    [module],
                    new Dictionary<string, IReadOnlyList<ModuleRules>> { [target.Name] = [module] });

            var consoleProject = Directory.GetFiles(Path.Combine(projectRoot, "Intermediate", "ProjectFiles"), "*TestConsole-X64_Build.vcxproj", SearchOption.AllDirectories)
                .Should().ContainSingle().Subject;
            var content = await File.ReadAllTextAsync(consoleProject);
            content.Should().Contain("<ProjectConfiguration Include=\"Development|x64\">");
            content.Should().Contain("--platform TestConsole --arch X64");
            content.Should().Contain("<PlasmaBuildDeployWithVisualStudio>false</PlasmaBuildDeployWithVisualStudio>");

            // F5 deploys and runs on the device through the plugin's deployer.
            var user = await File.ReadAllTextAsync(consoleProject + ".user");
            user.Should().Contain("<LocalDebuggerCommand>$(ComSpec)</LocalDebuggerCommand>");
            user.Should().Contain("<LocalDebuggerCommandArguments>/s /c \"plasmabuild run ConsoleLauncher -c Development --platform TestConsole --arch X64\"</LocalDebuggerCommandArguments>");
            user.Should().Contain($"<LocalDebuggerWorkingDirectory>{projectRoot}</LocalDebuggerWorkingDirectory>");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    private sealed class NoOpDeployer : IPlatformDeployer
    {
        public TargetPlatform Platform => TargetPlatform.FromName("TestConsole");

        public Task<int> DeployAsync(PlatformDeployRequest request, CancellationToken ct = default) => Task.FromResult(0);

        public Task<int> RunAsync(PlatformDeployRequest request, CancellationToken ct = default) => Task.FromResult(0);
    }

    private sealed class ConsoleLauncherTarget : TargetRules
    {
        public ConsoleLauncherTarget(BuildContext context) : base(context)
        {
            SupportedPlatforms.Clear();
            SupportedPlatforms.Add(TargetPlatform.FromName("TestConsole"));
            ExtraModules.Add("ConsoleAppModule");
        }
    }

    private sealed class ConsoleAppModule : ModuleRules
    {
        public ConsoleAppModule(BuildContext context) : base(context) { }
    }

    private sealed class ConsoleWorkspace : WorkspaceRules
    {
        public ConsoleWorkspace(BuildContext context) : base(context)
        {
            TargetNames.Add("ConsoleLauncherTarget");
        }
    }
}
