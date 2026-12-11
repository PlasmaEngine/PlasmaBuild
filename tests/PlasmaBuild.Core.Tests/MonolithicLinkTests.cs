// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// <see cref="LinkType.Monolithic"/> targets compile their library dependencies' modules and build no libraries.
/// </summary>
public class MonolithicLinkTests
{
    [Fact]
    public void Resolve_Modular_ImportsLibraryModules()
    {
        var (game, all, modules) = CreateGraph();

        var plan = ModuleOwnershipResolver.Resolve(game, all, modules);

        plan.CompileModules.Select(m => m.Name).Should().Equal("GameModule");
        plan.ImportTargets.Select(t => t.Name).Should().BeEquivalentTo("Core", "Base", "Plugin");
    }

    [Fact]
    public void Resolve_Monolithic_CompilesEveryLibraryModuleOnceInDependencyOrder()
    {
        var (game, all, modules) = CreateGraph();
        game.LinkType = LinkType.Monolithic;

        var plan = ModuleOwnershipResolver.Resolve(game, all, modules);

        plan.ImportTargets.Should().BeEmpty();
        plan.CompileModules.Select(m => m.Name).Should().OnlyHaveUniqueItems()
            .And.BeEquivalentTo("BaseModule", "CoreModule", "PluginModule", "GameModule");
        var names = plan.CompileModules.Select(m => m.Name).ToList();
        names.IndexOf("BaseModule").Should().BeLessThan(names.IndexOf("CoreModule"));
        names.Last().Should().Be("GameModule");
        plan.ReferencedModules.Should().Equal(plan.CompileModules);
    }

    [Fact]
    public void ResolveBuildOrder_Monolithic_SkipsLibrariesButKeepsOtherTargets()
    {
        var (game, all, _) = CreateGraph();
        var tool = new ToolTarget(CreateContext());
        tool.ExtraModules.Add("GameModule");
        game.TargetDependencies.Add("Tool");
        game.RuntimeTargets.Add("Plugin");
        game.LinkType = LinkType.Monolithic;

        var order = TargetDependencyResolver.ResolveBuildOrder(game, all.Append(tool).ToList());

        order.Select(t => t.Name).Should().Equal("Tool", "Game");
    }

    [Fact]
    public void MonolithicContext_MakesExecutablesMonolithicButNotLibraries()
    {
        var context = new BuildContext
        {
            Platform = TargetPlatform.Windows,
            Architecture = TargetArchitecture.X64,
            Configuration = BuildConfiguration.Development,
            ProjectRoot = "/test",
            OutputDirectory = "/test/bin",
            IntermediateDirectory = "/test/obj",
            LinkType = LinkType.Monolithic
        };
        var executable = new GameTarget(context);
        var library = new CoreTarget(context) { Type = TargetType.SharedLibrary };
        var optedOut = new ToolTarget(context) { LinkType = LinkType.Modular };

        executable.IsMonolithic.Should().BeTrue();
        library.IsMonolithic.Should().BeFalse();
        optedOut.IsMonolithic.Should().BeFalse();
        CreateContext().LinkType.Should().Be(LinkType.Default);
    }

    [Fact]
    public void ResolveBuildOrder_Modular_BuildsLibrariesFirst()
    {
        var (game, all, _) = CreateGraph();

        var order = TargetDependencyResolver.ResolveBuildOrder(game, all);

        order.Select(t => t.Name).Should().Equal("Base", "Core", "Plugin", "Game");
    }

    /// <summary>
    /// Game (executable) -> Core (shared) -> Base (shared), plus an optional Plugin (shared) that uses Core.
    /// </summary>
    private static (TargetRules Game, IReadOnlyList<TargetRules> All, IReadOnlyList<ModuleRules> Modules) CreateGraph()
    {
        var context = CreateContext();
        var baseModule = new BaseModule(context);
        var coreModule = new CoreModule(context);
        coreModule.PublicDependencies.Add("BaseModule");
        var pluginModule = new PluginModule(context);
        pluginModule.PrivateDependencies.Add("CoreModule");
        var gameModule = new GameModule(context);
        gameModule.PrivateDependencies.Add("CoreModule");

        var baseTarget = new BaseTarget(context) { Type = TargetType.SharedLibrary };
        baseTarget.ExtraModules.Add("BaseModule");
        var coreTarget = new CoreTarget(context) { Type = TargetType.SharedLibrary };
        coreTarget.ExtraModules.Add("CoreModule");
        coreTarget.TargetDependencies.Add("Base");
        var pluginTarget = new PluginTarget(context) { Type = TargetType.SharedLibrary };
        pluginTarget.ExtraModules.Add("PluginModule");
        pluginTarget.TargetDependencies.Add("Core");
        var gameTarget = new GameTarget(context);
        gameTarget.ExtraModules.Add("GameModule");
        gameTarget.TargetDependencies.Add("Core");
        gameTarget.OptionalTargetDependencies.Add("Plugin");

        return (gameTarget, [baseTarget, coreTarget, pluginTarget, gameTarget], [baseModule, coreModule, pluginModule, gameModule]);
    }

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

    private sealed class BaseTarget(BuildContext context) : TargetRules(context);

    private sealed class CoreTarget(BuildContext context) : TargetRules(context);

    private sealed class PluginTarget(BuildContext context) : TargetRules(context);

    private sealed class GameTarget(BuildContext context) : TargetRules(context);

    private sealed class ToolTarget(BuildContext context) : TargetRules(context);
}
