// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

public sealed class ModuleCompileEnvironmentTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCompileEnvironment-{Guid.NewGuid():N}");

    [Fact]
    public void GetIncludePaths_Module_IncludesOwnPublicAndPrivatePaths()
    {
        var context = CreateContext();
        var module = CreateModule(new Core(context), withPublic: true, withPrivate: true);
        module.PublicIncludePaths.Add("Include");
        module.PrivateIncludePaths.Add("Internal");

        var paths = new ModuleCompileEnvironment(_root, [module]).GetIncludePaths(module);

        var sourceDirectory = Path.Combine(_root, "Source/Core");
        paths.Should().Equal(
            sourceDirectory,
            Path.Combine(sourceDirectory, "Public"),
            Path.Combine(sourceDirectory, "Private"),
            Path.Combine(sourceDirectory, "Include"),
            Path.Combine(sourceDirectory, "Internal"));
    }

    [Fact]
    public void GetIncludePaths_Dependencies_ContributeOnlyPublicPathsTransitively()
    {
        var context = CreateContext();
        var app = CreateModule(new App(context));
        var engine = CreateModule(new Engine(context), withPublic: true, withPrivate: true);
        var core = CreateModule(new Core(context), withPublic: true, withPrivate: true);
        app.PrivateDependencies.Add("Engine");
        engine.PrivateDependencies.Add("Core");
        engine.PrivateIncludePaths.Add("EngineInternal");
        core.PublicIncludePaths.Add("CoreInclude");

        var paths = new ModuleCompileEnvironment(_root, [app, engine, core]).GetIncludePaths(app);

        paths.Should().Contain(Path.Combine(_root, "Source/Engine", "Public"))
            .And.Contain(Path.Combine(_root, "Source/Core", "Public"))
            .And.Contain(Path.Combine(_root, "Source/Core", "CoreInclude"))
            .And.NotContain(Path.Combine(_root, "Source/Engine", "Private"))
            .And.NotContain(Path.Combine(_root, "Source/Engine", "EngineInternal"))
            .And.NotContain(Path.Combine(_root, "Source/Core", "Private"));
    }

    [Fact]
    public void GetIncludePaths_UnknownDependencyAndRepeatedPaths_AreIgnored()
    {
        var context = CreateContext();
        var module = CreateModule(new Core(context));
        module.PublicDependencies.Add("Missing");
        module.PublicIncludePaths.Add(_root);
        module.PrivateIncludePaths.Add(_root);

        var paths = new ModuleCompileEnvironment(_root, [module]).GetIncludePaths(module);

        paths.Should().OnlyHaveUniqueItems();
        paths.Should().Contain(_root);
    }

    [Fact]
    public void GetDefinitions_StartWithConfigurationPlatformAndContextDefinitions()
    {
        var context = CreateContext(BuildConfiguration.Shipping, TargetPlatform.Linux, ["CONTEXT_VALUE=1"]);
        var module = CreateModule(new Core(context));
        var target = new TestTarget(context);
        target.GlobalDefinitions.Add("TARGET_VALUE=1");

        var definitions = new ModuleCompileEnvironment(_root, [module]).GetDefinitions(module, target, context);

        definitions.Should().StartWith(["PLASMABUILD_SHIPPING=1", "PLASMABUILD_LINUX=1", "CONTEXT_VALUE=1", "TARGET_VALUE=1"]);
    }

    [Fact]
    public void GetRuleDefinitions_DependenciesContributeOnlyPublicDefinitions()
    {
        var context = CreateContext();
        var app = CreateModule(new App(context));
        var engine = CreateModule(new Engine(context));
        var core = CreateModule(new Core(context));
        app.PrivateDefinitions.Add("APP_PRIVATE");
        app.PublicDependencies.Add("Engine");
        engine.PrivateDependencies.Add("Core");
        engine.PublicDefinitions.Add("ENGINE_PUBLIC");
        engine.PrivateDefinitions.Add("ENGINE_PRIVATE");
        core.PublicDefinitions.Add("CORE_PUBLIC");
        var target = new TestTarget(context);

        var definitions = new ModuleCompileEnvironment(_root, [app, engine, core]).GetRuleDefinitions(app, target);

        definitions.Should().Equal("APP_PRIVATE", "ENGINE_PUBLIC", "CORE_PUBLIC");
    }

    [Theory]
    [InlineData(BuildConfiguration.Debug, "PLASMABUILD_DEBUG=1")]
    [InlineData(BuildConfiguration.Release, "PLASMABUILD_RELEASE=1")]
    public void GetConfigurationDefinition_UsesBuildName(BuildConfiguration configuration, string expected)
    {
        ModuleCompileEnvironment.GetConfigurationDefinition(configuration).Should().Be(expected);
    }

    [Fact]
    public void ActionGraphBuilder_CompilesWithSharedEnvironment()
    {
        var context = CreateContext(globalDefinitions: ["CONTEXT_VALUE=1"]);
        var module = CreateModule(new Core(context), withPublic: true);
        module.PCHUsage = PCHUsage.NoPCHs;
        module.UseUnityBuild = false;
        File.WriteAllText(Path.Combine(_root, "Source/Core", "Main.cpp"), "int main() { return 0; }\n");
        var target = new TestTarget(context) { UseUnityBuild = false };
        target.GlobalDefinitions.Add("TARGET_VALUE=1");
        var toolchain = new Mock<IToolchain>();
        var commands = new ClangCommandBuilder();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(commands);
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-compiler");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-linker");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".o");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns("");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());

        var graph = new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(target, [module]);

        var compile = graph.Actions.Single(action => action.Type == ActionType.Compile);
        var arguments = File.ReadAllText(compile.Inputs.Single(input => input.Path.EndsWith(".rsp")).Path);
        var environment = new ModuleCompileEnvironment(_root, [module]);
        foreach (var definition in environment.GetDefinitions(module, target, context))
        {
            arguments.Should().Contain(definition);
        }

        foreach (var includePath in environment.GetIncludePaths(module))
        {
            arguments.Should().Contain(includePath);
        }
    }

    private BuildContext CreateContext(
        BuildConfiguration configuration = BuildConfiguration.Development,
        TargetPlatform? platform = null,
        List<string>? globalDefinitions = null) => new()
    {
        Platform = platform ?? TargetPlatform.Linux,
        Architecture = TargetArchitecture.X64,
        Configuration = configuration,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries"),
        GlobalDefinitions = globalDefinitions ?? []
    };

    private ModuleRules CreateModule(ModuleRules module, bool withPublic = false, bool withPrivate = false)
    {
        var sourceDirectory = Path.Combine(_root, "Source", module.Name);
        Directory.CreateDirectory(sourceDirectory);
        if (withPublic) Directory.CreateDirectory(Path.Combine(sourceDirectory, "Public"));
        if (withPrivate) Directory.CreateDirectory(Path.Combine(sourceDirectory, "Private"));
        module.SourceDirectory = $"Source/{module.Name}";
        return module;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class App(BuildContext context) : ModuleRules(context);
    private sealed class Engine(BuildContext context) : ModuleRules(context);
    private sealed class Core(BuildContext context) : ModuleRules(context);

    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
