// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// The project graph that <c>inspect</c> reports matches how builds resolve targets, modules and workspaces.
/// </summary>
public class ProjectGraphResolverTests
{
    private readonly BuildContext _context = CreateContext();

    [Fact]
    public void Resolve_ReportsInferredLinksBuildOrderAndModuleOwnership()
    {
        var (workspaces, targets, modules) = CreateProject();

        var graph = ProjectGraphResolver.Resolve(workspaces, targets, modules);

        var game = graph.Targets["Game"];
        game.Error.Should().BeNull();
        game.Links.Should().Equal(new TargetLink("Core", TargetLinkKind.Inferred, true, "GameModule", "CoreModule"));
        game.BuildOrder.Should().Equal("Base", "Core", "Game");
        game.ModuleClosure.Should().Equal("BaseModule", "CoreModule", "GameModule");
        game.CompiledModules.Should().Equal("GameModule");
        game.ImportedModules.Should().BeEquivalentTo(new[]
        {
            new ImportedModuleSet("Core", ["CoreModule"]),
            new ImportedModuleSet("Base", ["BaseModule"])
        });
        game.AbsorbedTargets.Should().BeEmpty();

        graph.Targets["Core"].CompiledModules.Should().Equal("CoreModule");
        graph.Targets["Core"].ImportedModules.Should().ContainSingle().Which.Target.Should().Be("Base");
    }

    [Fact]
    public void Resolve_ReportsWorkspaceTargetsAndWhatNothingUses()
    {
        var (workspaces, targets, modules) = CreateProject();

        var graph = ProjectGraphResolver.Resolve(workspaces, targets, modules);

        var main = graph.Workspaces["Main"];
        main.Error.Should().BeNull();
        main.Targets.Should().Equal("Game");
        main.BuildTargets.Should().Equal("Base", "Core", "Game");
        graph.UnusedTargets.Should().Equal("Tool");
        graph.UnusedModules.Should().Equal("OrphanModule");

        var core = graph.Modules["CoreModule"];
        core.Dependents.Should().Equal("GameModule");
        core.UsedByTargets.Should().BeEquivalentTo("Core", "Game");
        core.CompiledInto.Should().Equal("Core");
    }

    [Fact]
    public void Resolve_UsesCanonicalNamesAndMarksMissingOptionalTargets()
    {
        var (workspaces, targets, modules) = CreateProject();
        var tool = targets.Single(target => target.Name == "Tool");
        tool.TargetDependencies.Add("CoreTarget");
        tool.OptionalTargetDependencies.Add("Missing");
        tool.RuntimeTargets.Add("BaseTarget");

        var graph = ProjectGraphResolver.Resolve(workspaces, targets, modules);

        graph.Targets["Tool"].Links.Should().Equal(
            new TargetLink("Core", TargetLinkKind.Listed, true),
            new TargetLink("Missing", TargetLinkKind.Optional, false),
            new TargetLink("Base", TargetLinkKind.Runtime, true));
        graph.Targets["Tool"].BuildOrder.Should().Equal("Base", "Core", "Tool");
    }

    [Fact]
    public void Resolve_KeepsOtherTargetsWhenOneFails()
    {
        var (workspaces, targets, modules) = CreateProject();
        targets.Single(target => target.Name == "Tool").TargetDependencies.Add("Unknown");

        var graph = ProjectGraphResolver.Resolve(workspaces, targets, modules);

        var tool = graph.Targets["Tool"];
        tool.Error.Should().Contain("unknown target dependency 'Unknown'");
        tool.Links.Should().ContainSingle().Which.Should().Be(new TargetLink("Unknown", TargetLinkKind.Listed, false));
        graph.Targets["Game"].Error.Should().BeNull();
        graph.Targets["Game"].BuildOrder.Should().Equal("Base", "Core", "Game");
    }

    [Fact]
    public void Resolve_ReportsAWorkspaceThatCannotBeResolved()
    {
        var (workspaces, targets, modules) = CreateProject();
        var broken = new BrokenWorkspace(_context);
        broken.TargetNames.Add("Nowhere");

        var graph = ProjectGraphResolver.Resolve([.. workspaces, broken], targets, modules);

        graph.Workspaces["Broken"].Error.Should().Contain("unknown target 'Nowhere'");
        graph.Workspaces["Broken"].BuildTargets.Should().BeEmpty();
        graph.Workspaces["Main"].Error.Should().BeNull();
    }

    [Fact]
    public void Resolve_MonolithicTargetCompilesAndAbsorbsItsLibraries()
    {
        var (workspaces, targets, modules) = CreateProject();
        targets.Single(target => target.Name == "Game").LinkType = LinkType.Monolithic;

        var graph = ProjectGraphResolver.Resolve(workspaces, targets, modules);

        var game = graph.Targets["Game"];
        game.BuildOrder.Should().Equal("Game");
        game.CompiledModules.Should().Equal("BaseModule", "CoreModule", "GameModule");
        game.AbsorbedTargets.Should().BeEquivalentTo("Core", "Base");
        game.ImportedModules.Should().BeEmpty();
        graph.Modules["CoreModule"].CompiledInto.Should().BeEquivalentTo("Core", "Game");
    }

    private (IReadOnlyList<WorkspaceRules> Workspaces, IReadOnlyList<TargetRules> Targets, IReadOnlyList<ModuleRules> Modules)
        CreateProject()
    {
        var baseModule = new BaseModule(_context);
        var coreModule = new CoreModule(_context);
        coreModule.PublicDependencies.Add("BaseModule");
        var gameModule = new GameModule(_context);
        gameModule.PrivateDependencies.Add("CoreModule");
        var toolModule = new ToolModule(_context);
        var orphanModule = new OrphanModule(_context);

        var baseTarget = new BaseTarget(_context) { Type = TargetType.SharedLibrary };
        baseTarget.ExtraModules.Add("BaseModule");
        var coreTarget = new CoreTarget(_context) { Type = TargetType.SharedLibrary };
        coreTarget.ExtraModules.Add("CoreModule");
        var gameTarget = new GameTarget(_context);
        gameTarget.ExtraModules.Add("GameModule");
        var toolTarget = new ToolTarget(_context) { InferTargetDependencies = false };
        toolTarget.ExtraModules.Add("ToolModule");

        TargetRules[] targets = [baseTarget, coreTarget, gameTarget, toolTarget];
        ModuleRules[] modules = [baseModule, coreModule, gameModule, toolModule, orphanModule];
        TargetDependencyInference.Apply(targets, modules);

        var main = new MainWorkspace(_context);
        main.TargetNames.Add("Game");

        return ([main], targets, modules);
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

    private sealed class GameModule(BuildContext context) : ModuleRules(context);

    private sealed class ToolModule(BuildContext context) : ModuleRules(context);

    private sealed class OrphanModule(BuildContext context) : ModuleRules(context);

    private sealed class BaseTarget(BuildContext context) : TargetRules(context);

    private sealed class CoreTarget(BuildContext context) : TargetRules(context);

    private sealed class GameTarget(BuildContext context) : TargetRules(context);

    private sealed class ToolTarget(BuildContext context) : TargetRules(context);

    private sealed class MainWorkspace(BuildContext context) : WorkspaceRules(context);

    private sealed class BrokenWorkspace(BuildContext context) : WorkspaceRules(context);
}
