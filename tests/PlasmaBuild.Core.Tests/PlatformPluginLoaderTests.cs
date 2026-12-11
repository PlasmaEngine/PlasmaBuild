// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Tests;

[Collection(PlatformRegistryCollection.Name)]
public sealed class PlatformPluginLoaderTests : IDisposable
{
    private const string PluginSource = """
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using PlasmaBuild.Core.Configuration;
        using PlasmaBuild.Core.Interfaces;
        using PlasmaBuild.Core.Packaging;
        using PlasmaBuild.Core.Platforms;
        using PlasmaBuild.Core.Rules;

        namespace TestPlugin;

        public sealed class TestConsolePlugin : IPlatformPlugin, IPlatformTargetDefaults, IPlatformDeploymentProvider,
            IPlatformPackagingProvider
        {
            public IEnumerable<IPlatformPackager> CreatePackagers()
            {
                yield return new TestConsolePackager();
            }

            public void ConfigureTarget(TargetRules target, BuildContext context)
            {
                target.PostBuildSteps.Add(new BuildStep { Description = "TestConsole package", Command = "package" });
            }

            public IEnumerable<IPlatformDeployer> CreateDeployers()
            {
                yield return new TestConsoleDeployer();
            }

            public IEnumerable<PlatformDescriptor> GetPlatforms()
            {
                yield return new PlatformDescriptor
                {
                    Platform = TargetPlatform.FromName("TestConsole"),
                    Groups = new[] { "Console" },
                    IsSupportedByDefault = false,
                    VisualStudioPlatform = "TestConsole.x64"
                };
            }

            public IEnumerable<IPlatformSDK> CreateSDKs()
            {
                yield break;
            }
        }

        public sealed class TestConsolePackager : IPlatformPackager
        {
            public TargetPlatform Platform => TargetPlatform.FromName("TestConsole");

            public IEnumerable<BuildStep> CreatePackageSteps(PackageRequest request)
            {
                yield return new BuildStep { Description = "Package " + request.OutputName, Command = "package" };
            }
        }

        public sealed class TestConsoleDeployer : IPlatformDeployer
        {
            public TargetPlatform Platform => TargetPlatform.FromName("TestConsole");

            public Task<int> DeployAsync(PlatformDeployRequest request, CancellationToken ct = default) => Task.FromResult(0);

            public Task<int> RunAsync(PlatformDeployRequest request, CancellationToken ct = default)
            {
                request.Output("ran " + request.OutputName);
                return Task.FromResult(7);
            }
        }

        public static class TestConsoleSettings
        {
            // A property rather than a const so rule assemblies reference the plugin at runtime.
            public static string Definition => "TEST_CONSOLE_PLUGIN=1";
        }
        """;

    private readonly string _root;

    public PlatformPluginLoaderTests()
    {
        PlatformRegistry.ResetForTesting();
        PlatformPluginLoader.ResetForTesting();
        _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildPluginTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        PlatformRegistry.ResetForTesting();
        PlatformPluginLoader.ResetForTesting();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // Loaded plugin assemblies stay locked until the test process exits on Windows.
        }
    }

    [Fact]
    public void LoadFrom_RegistersPlatformsFromPlugin()
    {
        var pluginsDir = Path.Combine(_root, "plugins");
        CreatePlugin(Path.Combine(pluginsDir, "TestConsole"));

        var result = PlatformPluginLoader.LoadFrom([pluginsDir]);

        result.Errors.Should().BeEmpty();
        result.Loaded.Should().ContainSingle(plugin => plugin.Manifest.Id == "Test.Console");
        TargetPlatform.TryParse("TestConsole", out var platform).Should().BeTrue();
        PlatformRegistry.Get(platform)!.PluginId.Should().Be("Test.Console");
        PlatformRegistry.IsInGroup(platform, "Console").Should().BeTrue();
    }

    [Fact]
    public void LoadFrom_PluginPackagingProvider_RegistersPackagersForItsPlatform()
    {
        var pluginsDir = Path.Combine(_root, "plugins");
        CreatePlugin(Path.Combine(pluginsDir, "TestConsole"));

        PlatformPluginLoader.LoadFrom([pluginsDir]).Errors.Should().BeEmpty();

        TargetPlatform.TryParse("TestConsole", out var platform).Should().BeTrue();
        PlatformRegistry.GetPackagers(platform).Should().ContainSingle()
            .Which.GetType().Name.Should().Be("TestConsolePackager");
        PlatformRegistry.GetPackagers(TargetPlatform.Linux).Should().BeEmpty();
    }

    [Fact]
    public void LoadFrom_DirectoryThatIsItselfAPlugin_Loads()
    {
        var pluginDir = Path.Combine(_root, "TestConsole");
        CreatePlugin(pluginDir);

        var result = PlatformPluginLoader.LoadFrom([pluginDir]);

        result.Errors.Should().BeEmpty();
        result.Loaded.Should().HaveCount(1);
    }

    [Fact]
    public void LoadFrom_IncompatibleApiVersion_ReportsError()
    {
        var pluginsDir = Path.Combine(_root, "plugins");
        CreatePlugin(Path.Combine(pluginsDir, "TestConsole"), pluginApiVersion: "2.0");

        var result = PlatformPluginLoader.LoadFrom([pluginsDir]);

        result.Loaded.Should().BeEmpty();
        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("plugin API 2.0");
        TargetPlatform.TryParse("TestConsole", out _).Should().BeFalse();
    }

    [Fact]
    public void LoadFrom_MissingEntryAssembly_ReportsError()
    {
        var pluginDir = Path.Combine(_root, "plugins", "Broken");
        Directory.CreateDirectory(pluginDir);
        WriteManifest(pluginDir, "1.0", "Missing.dll");

        var result = PlatformPluginLoader.LoadFrom([Path.Combine(_root, "plugins")]);

        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("Missing.dll");
    }

    [Fact]
    public void LoadFrom_InvalidManifest_ReportsError()
    {
        var pluginDir = Path.Combine(_root, "plugins", "Invalid");
        Directory.CreateDirectory(pluginDir);
        File.WriteAllText(Path.Combine(pluginDir, PlatformPluginManifest.FileName), "{ \"id\": \"Only.Id\" }");

        var result = PlatformPluginLoader.LoadFrom([Path.Combine(_root, "plugins")]);

        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("missing required fields");
    }

    [Fact]
    public void LoadFrom_SamePluginInLowerPrioritySearchPath_IsSkipped()
    {
        var first = Path.Combine(_root, "first");
        var second = Path.Combine(_root, "second");
        CreatePlugin(Path.Combine(first, "TestConsole"));
        CreatePlugin(Path.Combine(second, "TestConsole"));

        var result = PlatformPluginLoader.LoadFrom([first, second]);

        result.Errors.Should().BeEmpty();
        result.Loaded.Should().ContainSingle().Which.Directory.Should().StartWith(first);
        result.Skipped.Should().ContainSingle();
    }

    [Fact]
    public void GetDefaultSearchPaths_IncludesProjectPlatformPluginFolders_AfterProjectPluginFolder()
    {
        var projectRoot = Path.Combine(_root, "project");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Platforms", "Zeta", "PlasmaBuild"));
        Directory.CreateDirectory(Path.Combine(projectRoot, "Platforms", "Alpha", "PlasmaBuild"));
        Directory.CreateDirectory(Path.Combine(projectRoot, "Platforms", "NoPlugin", "Source"));

        var paths = PlatformPluginLoader.GetDefaultSearchPaths(projectRoot);

        var projectFolder = Path.GetFullPath(Path.Combine(projectRoot, ".plasmabuild", "platforms"));
        var alpha = Path.GetFullPath(Path.Combine(projectRoot, "Platforms", "Alpha", "PlasmaBuild"));
        var zeta = Path.GetFullPath(Path.Combine(projectRoot, "Platforms", "Zeta", "PlasmaBuild"));
        var installFolder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "PlatformPlugins"));
        paths.Should().ContainInOrder(projectFolder, alpha, zeta, installFolder);
        paths.Should().NotContain(path => path.Contains("NoPlugin", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GetProjectPlatformPluginDirectories_ProjectWithoutPlatformsFolder_IsEmpty()
    {
        var projectRoot = Path.Combine(_root, "empty-project");
        Directory.CreateDirectory(projectRoot);

        PlatformPluginLoader.GetProjectPlatformPluginDirectories(projectRoot).Should().BeEmpty();
    }

    [Fact]
    public void LoadFrom_PluginShippedInProjectPlatformFolder_Loads()
    {
        var projectRoot = Path.Combine(_root, "project");
        CreatePlugin(Path.Combine(projectRoot, "Platforms", "TestConsole", "PlasmaBuild"));

        var result = PlatformPluginLoader.LoadFrom(PlatformPluginLoader.GetProjectPlatformPluginDirectories(projectRoot));

        result.Errors.Should().BeEmpty();
        result.Loaded.Should().ContainSingle().Which.Directory.Should()
            .Be(Path.Combine(projectRoot, "Platforms", "TestConsole", "PlasmaBuild"));
        TargetPlatform.TryParse("TestConsole", out _).Should().BeTrue();
    }

    [Fact]
    public async Task RuleCompiler_PlatformFolderRules_CompileOnlyWhenPluginIsLoaded()
    {
        var projectRoot = Path.Combine(_root, "project");
        var cacheDir = Path.Combine(projectRoot, "RuleCache");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Platforms", "TestConsole"));
        await File.WriteAllTextAsync(
            Path.Combine(projectRoot, "Core.module.cs"),
            """
            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;
            public class CoreModule : ModuleRules { public CoreModule(BuildContext context) : base(context) { } }
            """);
        await File.WriteAllTextAsync(
            Path.Combine(projectRoot, "Platforms", "TestConsole", "Core.TestConsole.module.cs"),
            """
            using PlasmaBuild.Core.Rules;
            [PlatformExtension("TestConsole")]
            public class CoreModuleTestConsole : ModuleExtension<CoreModule>
            {
                public override void Apply(CoreModule module)
                {
                    module.PrivateDefinitions.Add(TestPlugin.TestConsoleSettings.Definition);
                }
            }
            """);

        // Without the plugin the console rule file is skipped, so its plugin type reference is not compiled.
        var withoutPlugin = await new RuleCompiler(cacheDir).CompileRulesAsync(projectRoot);
        withoutPlugin.ModuleFiles.Should().ContainSingle();

        var pluginsDir = Path.Combine(_root, "plugins");
        CreatePlugin(Path.Combine(pluginsDir, "TestConsole"));
        PlatformPluginLoader.LoadFrom([pluginsDir]).Errors.Should().BeEmpty();

        var withPlugin = await new RuleCompiler(cacheDir).CompileRulesAsync(projectRoot);
        withPlugin.ModuleFiles.Should().HaveCount(2);

        var consoleModule = withPlugin.CreateModuleRules(CreateContext(TargetPlatform.FromName("TestConsole"), projectRoot)).Single();
        consoleModule.PrivateDefinitions.Should().Contain("TEST_CONSOLE_PLUGIN=1");

        var windowsModule = withPlugin.CreateModuleRules(CreateContext(TargetPlatform.Windows, projectRoot)).Single();
        windowsModule.PrivateDefinitions.Should().NotContain("TEST_CONSOLE_PLUGIN=1");
    }

    [Fact]
    public async Task PluginTargetDefaults_ApplyOnlyToPluginPlatform_AndRespectOptOut()
    {
        var projectRoot = Path.Combine(_root, "project");
        Directory.CreateDirectory(projectRoot);
        await File.WriteAllTextAsync(
            Path.Combine(projectRoot, "App.target.cs"),
            """
            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;
            public class AppTarget : TargetRules { public AppTarget(BuildContext context) : base(context) { } }
            public class ToolTarget : TargetRules { public ToolTarget(BuildContext context) : base(context) { UsePlatformDefaults = false; } }
            """);

        var pluginsDir = Path.Combine(_root, "plugins");
        CreatePlugin(Path.Combine(pluginsDir, "TestConsole"));
        PlatformPluginLoader.LoadFrom([pluginsDir]).Errors.Should().BeEmpty();

        var rules = await new RuleCompiler(Path.Combine(projectRoot, "RuleCache")).CompileRulesAsync(projectRoot);
        var consoleTargets = rules.CreateTargetRules(CreateContext(TargetPlatform.FromName("TestConsole"), projectRoot));
        var windowsTargets = rules.CreateTargetRules(CreateContext(TargetPlatform.Windows, projectRoot));

        consoleTargets.Single(target => target.Name == "App").PostBuildSteps
            .Should().ContainSingle(step => step.Description == "TestConsole package");
        consoleTargets.Single(target => target.Name == "Tool").PostBuildSteps.Should().BeEmpty();
        windowsTargets.Single(target => target.Name == "App").PostBuildSteps.Should().BeEmpty();
    }

    [Fact]
    public async Task PluginDeployer_IsRegisteredForItsPlatform()
    {
        var pluginsDir = Path.Combine(_root, "plugins");
        CreatePlugin(Path.Combine(pluginsDir, "TestConsole"));
        PlatformPluginLoader.LoadFrom([pluginsDir]).Errors.Should().BeEmpty();

        PlatformRegistry.GetDeployer(TargetPlatform.Windows).Should().BeNull();
        var deployer = PlatformRegistry.GetDeployer(TargetPlatform.FromName("TestConsole"));
        deployer.Should().NotBeNull();

        var projectRoot = Path.Combine(_root, "project");
        var context = CreateContext(TargetPlatform.FromName("TestConsole"), projectRoot);
        var output = new List<string>();
        var exitCode = await deployer!.RunAsync(new PlatformDeployRequest
        {
            Target = new SampleTarget(context),
            Context = context,
            Output = output.Add
        });

        exitCode.Should().Be(7);
        output.Should().Equal("ran Sample");
    }

    private sealed class SampleTarget : TargetRules
    {
        public SampleTarget(BuildContext context) : base(context) { }
    }

    [Fact]
    public async Task RuleCompiler_UnscopedExtension_AppliesToAllPlatformsAndTargets()
    {
        var projectRoot = Path.Combine(_root, "project");
        Directory.CreateDirectory(projectRoot);
        await File.WriteAllTextAsync(
            Path.Combine(projectRoot, "App.target.cs"),
            """
            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;
            public class AppTarget : TargetRules { public AppTarget(BuildContext context) : base(context) { } }
            public class AppTargetExtension : TargetExtension<AppTarget>
            {
                public override void Apply(AppTarget target)
                {
                    target.GlobalDefinitions.Add($"EXTENDED_FOR_{Context.Platform}");
                }
            }
            """);

        var rules = await new RuleCompiler(Path.Combine(projectRoot, "RuleCache")).CompileRulesAsync(projectRoot);
        var target = rules.CreateTargetRules(CreateContext(TargetPlatform.Linux, projectRoot)).Single();

        target.GlobalDefinitions.Should().Contain("EXTENDED_FOR_Linux");
    }

    private static BuildContext CreateContext(TargetPlatform platform, string projectRoot) => new()
    {
        Platform = platform,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = projectRoot,
        OutputDirectory = Path.Combine(projectRoot, "Binaries"),
        IntermediateDirectory = Path.Combine(projectRoot, "Intermediate")
    };

    private static void CreatePlugin(string directory, string pluginApiVersion = "1.0")
    {
        Directory.CreateDirectory(directory);
        CompilePluginAssembly(Path.Combine(directory, "TestPlugin.dll"));
        WriteManifest(directory, pluginApiVersion, "TestPlugin.dll");
    }

    private static void WriteManifest(string directory, string pluginApiVersion, string entryAssembly)
    {
        File.WriteAllText(
            Path.Combine(directory, PlatformPluginManifest.FileName),
            $$"""
            {
              "id": "Test.Console",
              "version": "1.0.0",
              "pluginApiVersion": "{{pluginApiVersion}}",
              "entryAssembly": "{{entryAssembly}}",
              "platforms": [ "TestConsole" ]
            }
            """);
    }

    private static void CompilePluginAssembly(string outputPath)
    {
        var references = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!.ToString()!
            .Split(Path.PathSeparator)
            .Where(File.Exists)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(IPlatformPlugin).Assembly.Location))
            .ToList();

        var compilation = CSharpCompilation.Create(
            "TestPlugin",
            [CSharpSyntaxTree.ParseText(PluginSource)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var result = compilation.Emit(outputPath);
        result.Success.Should().BeTrue(string.Join("\n", result.Diagnostics));
    }
}
