// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Target dependencies follow from module dependencies when a module is built by a library target.
/// </summary>
public class TargetDependencyInferenceTests
{
    private readonly BuildContext _context = CreateContext();

    [Fact]
    public void Apply_AddsLibraryTargetThatBuildsADependencyModule()
    {
        var (game, core, _, targets, modules) = CreateGraph();

        TargetDependencyInference.Apply(targets, modules);

        game.TargetDependencies.Should().Equal("Core");
        game.InferredTargetDependencies.Should().ContainSingle()
            .Which.Should().Be(new InferredTargetDependency("Core", "GameModule", "CoreModule"));
        core.TargetDependencies.Should().Equal("Base");
        TargetDependencyResolver.ResolveBuildOrder(game, targets).Select(t => t.Name).Should().Equal("Base", "Core", "Game");
    }

    [Fact]
    public void Apply_StopsAtModulesOwnedByOtherTargets()
    {
        var (game, _, _, targets, modules) = CreateGraph();

        TargetDependencyInference.Apply(targets, modules);

        // BaseModule is reached through CoreModule, which the Core target builds and imports Base for.
        game.TargetDependencies.Should().NotContain("Base");
    }

    [Fact]
    public void Apply_WalksThroughModulesNoTargetBuilds()
    {
        var (game, _, _, targets, modules) = CreateGraph();
        var vendor = new VendorModule(_context) { Type = ModuleType.ThirdParty };
        vendor.PublicDependencies.Add("BaseModule");
        Module(modules, "GameModule").PrivateDependencies.Clear();
        Module(modules, "GameModule").PrivateDependencies.Add("VendorModule");

        TargetDependencyInference.Apply(targets, [.. modules, vendor]);

        game.InferredTargetDependencies.Should().ContainSingle()
            .Which.Should().Be(new InferredTargetDependency("Base", "VendorModule", "BaseModule"));
    }

    [Fact]
    public void Apply_FollowsRuntimeModuleDependencies()
    {
        var (game, _, plugin, targets, modules) = CreateGraph();
        Module(modules, "GameModule").RuntimeDependencies.Add("PluginModule");

        TargetDependencyInference.Apply(targets, modules);

        game.TargetDependencies.Should().Contain(plugin.Name);
    }

    [Fact]
    public void Apply_KeepsExplicitDependenciesWithoutDuplicates()
    {
        var (game, _, _, targets, modules) = CreateGraph();
        game.TargetDependencies.Add("CoreTarget");

        TargetDependencyInference.Apply(targets, modules);

        game.TargetDependencies.Should().Equal("CoreTarget");
        game.InferredTargetDependencies.Should().BeEmpty();
    }

    [Fact]
    public void Apply_DoesNotPromoteOptionalOrRuntimeTargets()
    {
        var (game, _, _, targets, modules) = CreateGraph();
        game.OptionalTargetDependencies.Add("Core");

        TargetDependencyInference.Apply(targets, modules);

        game.TargetDependencies.Should().BeEmpty();
    }

    [Fact]
    public void Apply_RespectsOptOut()
    {
        var (game, _, _, targets, modules) = CreateGraph();
        game.InferTargetDependencies = false;

        TargetDependencyInference.Apply(targets, modules);

        game.TargetDependencies.Should().BeEmpty();
        game.InferredTargetDependencies.Should().BeEmpty();
    }

    [Fact]
    public void Apply_IgnoresExecutablesDisabledAndUnsupportedTargets()
    {
        var (game, core, _, targets, modules) = CreateGraph();
        core.Enabled = false;
        var tool = new ToolTarget(_context);
        tool.ExtraModules.Add("BaseModule");
        var baseTarget = targets.Single(t => t.Name == "Base");
        baseTarget.SupportedPlatforms.Remove(TargetPlatform.Windows);

        TargetDependencyInference.Apply([.. targets, tool], modules);

        game.TargetDependencies.Should().BeEmpty("the module's library is disabled and the other builders are not libraries for this platform");
    }

    [Fact]
    public void Apply_SkipsModulesBuiltByMoreThanOneLibrary()
    {
        var (game, _, _, targets, modules) = CreateGraph();
        var second = new SecondCoreTarget(_context) { Type = TargetType.SharedLibrary };
        second.ExtraModules.Add("CoreModule");

        TargetDependencyInference.Apply([.. targets, second], modules);

        game.TargetDependencies.Should().Equal(new[] { "Base" }, "the ambiguous module is compiled by the game, which then needs Base");
    }

    [Fact]
    public void ResolveBuildOrder_CycleThroughInferredDependencyNamesTheModules()
    {
        var (game, core, _, targets, modules) = CreateGraph();
        core.TargetDependencies.Add("Game");
        game.Type = TargetType.SharedLibrary;
        game.ExtraModules.Clear();
        game.LaunchModuleName = "GameModule";

        TargetDependencyInference.Apply(targets, modules);
        var act = () => TargetDependencyResolver.ResolveBuildOrder(game, targets);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Circular target dependency detected: Game -> Core (inferred: module 'GameModule' depends on 'CoreModule') -> Game*")
            .WithMessage("*InferTargetDependencies = false on 'Game'*");
    }

    [Fact]
    public void ResolveBuildOrder_CycleMessageStartsAtTheRepeatedTarget()
    {
        var context = _context;
        var tool = new ToolTarget(context);
        var core = new CoreTarget(context);
        var baseTarget = new BaseTarget(context);
        tool.TargetDependencies.Add("Core");
        core.TargetDependencies.Add("Base");
        baseTarget.TargetDependencies.Add("Core");

        var act = () => TargetDependencyResolver.ResolveBuildOrder(tool, [tool, core, baseTarget]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Circular target dependency detected: Core -> Base -> Core");
    }

    [Fact]
    public async Task CreateTargetRules_InfersDependenciesAndCreatesModulesOncePerContext()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildInferenceTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(projectRoot);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Rules.module.cs"), """
                using PlasmaBuild.Core.Configuration;
                using PlasmaBuild.Core.Rules;
                public static class ConstructionCounter { public static int Count; }
                public class EngineModule : ModuleRules { public EngineModule(BuildContext context) : base(context) { ConstructionCounter.Count++; } }
                public class AppModule : ModuleRules { public AppModule(BuildContext context) : base(context) { PrivateDependencies.Add("EngineModule"); } }
                """);
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Rules.target.cs"), """
                using PlasmaBuild.Core.Configuration;
                using PlasmaBuild.Core.Rules;
                public class EngineTarget : TargetRules { public EngineTarget(BuildContext context) : base(context) { Type = TargetType.SharedLibrary; ExtraModules.Add("EngineModule"); } }
                public class AppTarget : TargetRules { public AppTarget(BuildContext context) : base(context) { LaunchModuleName = "AppModule"; } }
                """);
            var rules = await new RuleCompiler(Path.Combine(projectRoot, "Intermediate", "RuleCache")).CompileRulesAsync(projectRoot);
            var context = CreateContext();

            var targets = rules.CreateTargetRules(context);
            var modules = rules.CreateModuleRules(context);

            targets.Single(t => t.Name == "App").TargetDependencies.Should().Equal("Engine");
            modules.Should().BeSameAs(rules.CreateModuleRules(context));
            var counter = modules.First().GetType().Assembly.GetType("ConstructionCounter")!.GetField("Count")!;
            counter.GetValue(null).Should().Be(1);
            rules.CreateModuleRules(CreateContext()).Should().NotBeSameAs(modules);
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CreateTargetRules_OptedOutExecutableWithoutTargetDependencies_CompilesLibraryModulesAndImportsNothing()
    {
        // A sample executable that names no target dependencies and compiles a module depending on a module that a
        // shared library target builds. The opt-out keeps it compiling that module itself instead of importing the
        // library; the same target without the opt-out imports it.
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildInferenceTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(projectRoot);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Rules.module.cs"), """
                using PlasmaBuild.Core.Configuration;
                using PlasmaBuild.Core.Rules;
                public class EngineModule : ModuleRules { public EngineModule(BuildContext context) : base(context) { } }
                public class SampleModule : ModuleRules { public SampleModule(BuildContext context) : base(context) { PublicDependencies.Add("EngineModule"); } }
                """);
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Rules.target.cs"), """
                using PlasmaBuild.Core.Configuration;
                using PlasmaBuild.Core.Rules;
                public class EngineTarget : TargetRules { public EngineTarget(BuildContext context) : base(context) { Type = TargetType.SharedLibrary; ExtraModules.Add("EngineModule"); } }
                public class SampleTarget : TargetRules
                {
                    public SampleTarget(BuildContext context) : base(context)
                    {
                        Type = TargetType.Executable;
                        InferTargetDependencies = false;
                        ExtraModules.Add("SampleModule");
                    }
                }
                public class InferredSampleTarget : TargetRules { public InferredSampleTarget(BuildContext context) : base(context) { Type = TargetType.Executable; ExtraModules.Add("SampleModule"); } }
                """);
            var rules = await new RuleCompiler(Path.Combine(projectRoot, "Intermediate", "RuleCache")).CompileRulesAsync(projectRoot);
            var context = CreateContext();
            var targets = rules.CreateTargetRules(context);
            var modules = rules.CreateModuleRules(context);

            var sample = targets.Single(t => t.Name == "Sample");
            sample.TargetDependencies.Should().BeEmpty();
            sample.InferredTargetDependencies.Should().BeEmpty();
            var plan = ModuleOwnershipResolver.Resolve(sample, targets, modules);
            plan.CompileModules.Select(m => m.Name).Should().BeEquivalentTo("EngineModule", "SampleModule");
            plan.ImportTargets.Should().BeEmpty();

            var inferredPlan = ModuleOwnershipResolver.Resolve(targets.Single(t => t.Name == "InferredSample"), targets, modules);
            inferredPlan.CompileModules.Select(m => m.Name).Should().Equal("SampleModule");
            inferredPlan.ImportTargets.Select(t => t.Name).Should().Equal("Engine");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    /// <summary>
    /// Game (executable, GameModule) uses CoreModule from Core (shared), which uses BaseModule from Base (shared).
    /// Plugin (shared) builds PluginModule. No target names its dependencies.
    /// </summary>
    private (TargetRules Game, TargetRules Core, TargetRules Plugin, IReadOnlyList<TargetRules> Targets, IReadOnlyList<ModuleRules> Modules)
        CreateGraph()
    {
        var baseModule = new BaseModule(_context);
        var coreModule = new CoreModule(_context);
        coreModule.PublicDependencies.Add("BaseModule");
        var pluginModule = new PluginModule(_context);
        pluginModule.PrivateDependencies.Add("CoreModule");
        var gameModule = new GameModule(_context);
        gameModule.PrivateDependencies.Add("CoreModule");

        var baseTarget = new BaseTarget(_context) { Type = TargetType.SharedLibrary };
        baseTarget.ExtraModules.Add("BaseModule");
        var coreTarget = new CoreTarget(_context) { Type = TargetType.SharedLibrary };
        coreTarget.ExtraModules.Add("CoreModule");
        var pluginTarget = new PluginTarget(_context) { Type = TargetType.SharedLibrary };
        pluginTarget.ExtraModules.Add("PluginModule");
        var gameTarget = new GameTarget(_context);
        gameTarget.ExtraModules.Add("GameModule");

        return (gameTarget, coreTarget, pluginTarget,
            [baseTarget, coreTarget, pluginTarget, gameTarget],
            [baseModule, coreModule, pluginModule, gameModule]);
    }

    private static ModuleRules Module(IReadOnlyList<ModuleRules> modules, string name) => modules.Single(m => m.Name == name);

    private static BuildContext CreateContext() => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = "/test",
        OutputDirectory = "/test/bin",
        IntermediateDirectory = "/test/obj"
    };

    private sealed class BaseModule(BuildContext context) : ModuleRules(context);

    private sealed class CoreModule(BuildContext context) : ModuleRules(context);

    private sealed class PluginModule(BuildContext context) : ModuleRules(context);

    private sealed class GameModule(BuildContext context) : ModuleRules(context);

    private sealed class VendorModule(BuildContext context) : ModuleRules(context);

    private sealed class BaseTarget(BuildContext context) : TargetRules(context);

    private sealed class CoreTarget(BuildContext context) : TargetRules(context);

    private sealed class SecondCoreTarget(BuildContext context) : TargetRules(context);

    private sealed class PluginTarget(BuildContext context) : TargetRules(context);

    private sealed class GameTarget(BuildContext context) : TargetRules(context);

    private sealed class ToolTarget(BuildContext context) : TargetRules(context);
}
