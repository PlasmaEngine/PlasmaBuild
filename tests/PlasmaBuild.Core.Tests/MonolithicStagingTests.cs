// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// A monolithic target stages the runtime files of the library targets and modules it absorbs.
/// </summary>
public sealed class MonolithicStagingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildMonolithicStagingTests-{Guid.NewGuid():N}");
    private readonly BuildContext _context;

    public MonolithicStagingTests()
    {
        _context = new BuildContext
        {
            Platform = TargetPlatform.Windows,
            Architecture = TargetArchitecture.X64,
            Configuration = BuildConfiguration.Development,
            ProjectRoot = _root,
            OutputDirectory = Path.Combine(_root, "Binaries"),
            IntermediateDirectory = Path.Combine(_root, "Intermediate")
        };
    }

    [Fact]
    public void Resolve_Monolithic_ListsTheAbsorbedLibraryTargets()
    {
        var (game, all, modules) = CreateGraph();
        game.LinkType = LinkType.Monolithic;

        var plan = ModuleOwnershipResolver.Resolve(game, all, modules);

        plan.AbsorbedTargets.Select(target => target.Name).Should().BeEquivalentTo("Core", "Base");
    }

    [Fact]
    public void Resolve_Modular_AbsorbsNothing()
    {
        var (game, all, modules) = CreateGraph();

        ModuleOwnershipResolver.Resolve(game, all, modules).AbsorbedTargets.Should().BeEmpty();
    }

    [Fact]
    public void Build_Monolithic_StagesFilesOfAbsorbedTargetsAndModules()
    {
        var (game, all, modules) = CreateGraph();
        game.LinkType = LinkType.Monolithic;

        var stages = StagedFiles(game, all, modules);

        stages.Should().BeEquivalentTo("base.dat", "core.ini", Path.Combine("Plugins", "core.json"), "game.ini");
    }

    [Fact]
    public void Build_Modular_LeavesLibraryFilesToTheLibraries()
    {
        var (game, all, modules) = CreateGraph();

        StagedFiles(game, all, modules).Should().Equal("game.ini");
        StagedFiles(all.Single(target => target.Name == "Core"), all, modules)
            .Should().BeEquivalentTo("core.ini", Path.Combine("Plugins", "core.json"));
    }

    private List<string> StagedFiles(TargetRules target, IReadOnlyList<TargetRules> all, IReadOnlyList<ModuleRules> modules)
    {
        var plan = ModuleOwnershipResolver.Resolve(target, all, modules);
        var builder = new ActionGraphBuilder(_context, CreateToolchain(), new Sha256DigestCalculator())
        {
            AbsorbedTargets = plan.AbsorbedTargets
        };
        var graph = builder.Build(target, plan.CompileModules, plan.ReferencedModules, []);
        return graph.Actions.Where(action => action.Type == ActionType.Copy)
            .Select(action => Path.GetRelativePath(Path.Combine(_root, "Binaries"), action.Outputs.Single().Path))
            .ToList();
    }

    /// <summary>
    /// Game (executable) -> Core (shared) -> Base (shared). BaseModule stages base.dat, the Core target stages its
    /// plugin folder, CoreModule stages core.ini and the Game target stages game.ini.
    /// </summary>
    private (TargetRules Game, IReadOnlyList<TargetRules> All, IReadOnlyList<ModuleRules> Modules) CreateGraph()
    {
        foreach (var file in new[] { "Data/base.dat", "Data/core.ini", "Data/game.ini", "Plugins/core.json", "Source/Main.cpp" })
        {
            var path = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "data");
        }

        var context = _context;
        var baseModule = new BaseModule(context) { SourceDirectory = "Source", PCHUsage = PCHUsage.NoPCHs, UseUnityBuild = false };
        baseModule.RuntimeDependencies.AddFile("Data/base.dat");
        var coreModule = new CoreModule(context) { SourceDirectory = "Source", PCHUsage = PCHUsage.NoPCHs, UseUnityBuild = false };
        coreModule.PublicDependencies.Add("BaseModule");
        coreModule.RuntimeDependencies.AddFile("Data/core.ini");
        var gameModule = new GameModule(context) { SourceDirectory = "Source", PCHUsage = PCHUsage.NoPCHs, UseUnityBuild = false };
        gameModule.PrivateDependencies.Add("CoreModule");

        var baseTarget = new BaseTarget(context) { Type = TargetType.SharedLibrary, UseUnityBuild = false };
        baseTarget.ExtraModules.Add("BaseModule");
        var coreTarget = new CoreTarget(context) { Type = TargetType.SharedLibrary, UseUnityBuild = false };
        coreTarget.ExtraModules.Add("CoreModule");
        coreTarget.TargetDependencies.Add("Base");
        coreTarget.RuntimeDependencies.AddDirectory("Plugins");
        var gameTarget = new GameTarget(context) { UseUnityBuild = false };
        gameTarget.ExtraModules.Add("GameModule");
        gameTarget.TargetDependencies.Add("Core");
        gameTarget.RuntimeDependencies.AddFile("Data/game.ini");

        return (gameTarget, [baseTarget, coreTarget, gameTarget], [baseModule, coreModule, gameModule]);
    }

    private static IToolchain CreateToolchain()
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new MsvcCommandBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-compiler");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-linker");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.SharedLibraryExtension).Returns(".dll");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return toolchain.Object;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class BaseModule(BuildContext context) : ModuleRules(context);

    private sealed class CoreModule(BuildContext context) : ModuleRules(context);

    private sealed class GameModule(BuildContext context) : ModuleRules(context);

    private sealed class BaseTarget(BuildContext context) : TargetRules(context);

    private sealed class CoreTarget(BuildContext context) : TargetRules(context);

    private sealed class GameTarget(BuildContext context) : TargetRules(context);
}
