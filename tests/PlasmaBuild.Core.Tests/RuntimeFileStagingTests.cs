// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Files, directories and globs staged through <see cref="RuntimeDependencyList"/> become incremental copy actions.
/// </summary>
public sealed class RuntimeFileStagingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildStagingTests-{Guid.NewGuid():N}");
    private string Output => Path.Combine(_root, "Binaries");

    [Fact]
    public void RuntimeDependencyList_KeepsModuleNamesAndFilesApart()
    {
        var dependencies = new RuntimeDependencyList { "PluginModule" };

        dependencies.AddFile("Data/config.ini").AddDirectory("Content", "Data").AddGlob("Lib/*.dll");

        dependencies.Should().Equal("PluginModule");
        dependencies.Files.Should().Equal(
            new RuntimeFile(RuntimeFileKind.File, "Data/config.ini", null),
            new RuntimeFile(RuntimeFileKind.Directory, "Content", "Data"),
            new RuntimeFile(RuntimeFileKind.Glob, "Lib/*.dll", null));
    }

    [Fact]
    public void RuntimeDependencyList_RejectsAbsoluteDestinationsAndEmptySources()
    {
        var dependencies = new RuntimeDependencyList();

        FluentActions.Invoking(() => dependencies.AddFile("a.txt", Path.GetFullPath("/elsewhere/a.txt")))
            .Should().Throw<ArgumentException>().WithMessage("*relative to the output directory*");
        FluentActions.Invoking(() => dependencies.AddFile(" ")).Should().Throw<ArgumentException>();
        dependencies.Files.Should().BeEmpty();
    }

    [Fact]
    public void Resolve_File_DefaultsToItsNameInTheOutputDirectory()
    {
        WriteFile("Data/config.ini");

        var staged = Resolve(new RuntimeDependencyList().AddFile("Data/config.ini").AddFile("Data/config.ini", "Config/app.ini"));

        staged.Select(file => (Relative(file.Destination), file.Source)).Should().BeEquivalentTo(new[]
        {
            ("config.ini", Source("Data/config.ini")),
            (Path.Combine("Config", "app.ini"), Source("Data/config.ini"))
        });
    }

    [Fact]
    public void Resolve_Directory_KeepsLayoutUnderItsName()
    {
        WriteFile("Content/a.txt");
        WriteFile("Content/Sub/b.txt");

        Resolve(new RuntimeDependencyList().AddDirectory("Content")).Select(file => Relative(file.Destination))
            .Should().BeEquivalentTo(Path.Combine("Content", "a.txt"), Path.Combine("Content", "Sub", "b.txt"));
        Resolve(new RuntimeDependencyList().AddDirectory("Content", ".")).Select(file => Relative(file.Destination))
            .Should().BeEquivalentTo("a.txt", Path.Combine("Sub", "b.txt"));
    }

    [Fact]
    public void Resolve_MissingDirectory_Fails()
    {
        var act = () => Resolve(new RuntimeDependencyList().AddDirectory("Missing"));

        act.Should().Throw<InvalidOperationException>().WithMessage("*'Module' stages the directory*Missing*does not exist*");
    }

    [Fact]
    public void Resolve_Glob_MatchesWithinAFolderOrAcrossFolders()
    {
        WriteFile("Lib/bin/a.dll");
        WriteFile("Lib/bin/a.pdb");
        WriteFile("Lib/bin/x64/b.dll");
        WriteFile("Assets/Maps/One/map.json");
        WriteFile("Assets/top.json");

        Resolve(new RuntimeDependencyList().AddGlob("Lib/bin/*.dll")).Select(file => Relative(file.Destination))
            .Should().Equal("a.dll");
        Resolve(new RuntimeDependencyList().AddGlob("Assets/**/*.json", "Data")).Select(file => Relative(file.Destination))
            .Should().BeEquivalentTo(Path.Combine("Data", "Maps", "One", "map.json"), Path.Combine("Data", "top.json"));
        Resolve(new RuntimeDependencyList().AddGlob("Nothing/*.dll")).Should().BeEmpty();
    }

    [Theory]
    [InlineData("*.dll", "a.dll", true)]
    [InlineData("*.dll", "x/a.dll", false)]
    [InlineData("**/*.dll", "a.dll", true)]
    [InlineData("**/*.dll", "x/y/a.dll", true)]
    [InlineData("x/**", "x/y/a.dll", true)]
    [InlineData("a?.txt", "ab.txt", true)]
    [InlineData("a?.txt", "a/.txt", false)]
    public void GlobToRegex_MatchesLikeAShellGlob(string pattern, string path, bool expected)
    {
        System.Text.RegularExpressions.Regex.IsMatch(path, RuntimeFileStaging.GlobToRegex(pattern)).Should().Be(expected);
    }

    [Fact]
    public void Resolve_SameFileTwice_IsStagedOnce_DifferentSourcesForOneDestination_Fail()
    {
        WriteFile("A/config.ini");
        WriteFile("B/config.ini");
        var first = new RuntimeDependencyList().AddFile("A/config.ini");
        var second = new RuntimeDependencyList().AddFile("A/config.ini");

        RuntimeFileStaging.Resolve(Owned(("First", first), ("Second", second)), _root, Output).Should().ContainSingle();

        second.AddFile("B/config.ini");
        var act = () => RuntimeFileStaging.Resolve(Owned(("First", first), ("Second", second)), _root, Output);
        act.Should().Throw<InvalidOperationException>().WithMessage("'First' and 'Second' both stage*config.ini*");
    }

    [Fact]
    public void Copy_CopiesAndMarksTheCopyNewerThanItsSource()
    {
        WriteFile("Data/config.ini", "value=1");
        File.SetLastWriteTimeUtc(Source("Data/config.ini"), DateTime.UtcNow.AddDays(1));
        var file = new StagedFile(Source("Data/config.ini"), Path.Combine(Output, "Config", "config.ini"), "Module");

        RuntimeFileStaging.Copy(file).Success.Should().BeTrue();

        File.ReadAllText(file.Destination).Should().Be("value=1");
        File.GetLastWriteTimeUtc(file.Destination).Should().BeAfter(DateTime.UtcNow.AddMinutes(-1));
        Directory.GetFiles(Path.GetDirectoryName(file.Destination)!).Should().ContainSingle("no temporary file is left");
    }

    [Fact]
    public void Copy_LockedDestinationWithSameContents_Succeeds()
    {
        WriteFile("Lib/a.dll", "binary");
        var file = new StagedFile(Source("Lib/a.dll"), Path.Combine(Output, "a.dll"), "Module");
        RuntimeFileStaging.Copy(file);
        File.SetLastWriteTimeUtc(Source("Lib/a.dll"), DateTime.UtcNow.AddDays(1));

        using (new FileStream(file.Destination, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            RuntimeFileStaging.Copy(file).Success.Should().BeTrue();
        }
    }

    [Fact]
    public void Copy_MissingSource_FailsNamingTheOwner()
    {
        var result = RuntimeFileStaging.Copy(new StagedFile(Source("Missing.dll"), Path.Combine(Output, "Missing.dll"), "Vendor"));

        result.Success.Should().BeFalse();
        result.StandardError.Should().Contain("Missing.dll").And.Contain("'Vendor'");
    }

    [Fact]
    public void Build_StagesFilesOfCompiledModulesAndTheTarget()
    {
        WriteFile("Data/module.ini");
        WriteFile("Data/target.ini");
        var context = CreateContext();
        var module = CreateModule(context);
        module.RuntimeDependencies.AddFile("Data/module.ini");
        var target = new TestTarget(context) { UseUnityBuild = false };
        target.RuntimeDependencies.AddFile("Data/target.ini", "Config/target.ini");

        var graph = Build(context, target, [module]);

        var stages = graph.Actions.Where(action => action.Type == ActionType.Copy).ToList();
        stages.Select(action => action.Description).Should()
            .BeEquivalentTo("Stage module.ini", $"Stage {Path.Combine("Config", "target.ini")}");
        stages.Should().OnlyContain(action => !action.CanExecuteRemotely && action.ManagedAction != null);
        stages.Single(action => action.Description == "Stage module.ini").ModuleName.Should().Be("TestModule");
    }

    [Fact]
    public void Build_ModulesImportedFromLibraries_AreNotStaged()
    {
        WriteFile("Data/imported.ini");
        var context = CreateContext();
        var module = CreateModule(context);
        var imported = new ImportedModule(context) { SourceDirectory = "Missing" };
        imported.RuntimeDependencies.AddFile("Data/imported.ini");
        var target = new TestTarget(context) { UseUnityBuild = false };

        var graph = new ActionGraphBuilder(context, CreateToolchain(), new Sha256DigestCalculator())
            .Build(target, [module], [module, imported], []);

        graph.Actions.Should().NotContain(action => action.Type == ActionType.Copy);
    }

    [Fact]
    public async Task Build_StagedFile_IsCopiedOnceUntilTheSourceChanges()
    {
        WriteFile("Data/config.ini", "value=1");
        var context = CreateContext();
        var module = CreateModule(context);
        module.RuntimeDependencies.AddFile("Data/config.ini");
        var target = new TestTarget(context) { UseUnityBuild = false };

        var first = Stage(Build(context, target, [module]));
        (await first.ManagedAction!(new BuildStepContext { WorkingDirectory = _root, Environment = first.Environment }, default))
            .Success.Should().BeTrue();
        await first.CommitIncrementalInputStateAsync();

        var second = Build(context, target, [module]);
        second.IsUpToDate(Stage(second)).Should().BeTrue();

        // A replaced source is copied again even when its time stamp is older than the copy.
        WriteFile("Data/config.ini", "value=22");
        File.SetLastWriteTimeUtc(Source("Data/config.ini"), DateTime.UtcNow.AddDays(-1));
        var third = Build(context, target, [module]);
        third.IsUpToDate(Stage(third)).Should().BeFalse();
    }

    [Fact]
    public void Build_StagedSource_IsFingerprintedWithoutReadingIt()
    {
        WriteFile("Data/config.ini", "value=1");
        var context = CreateContext();
        var module = CreateModule(context);
        module.RuntimeDependencies.AddFile("Data/config.ini");
        var target = new TestTarget(context) { UseUnityBuild = false };

        var first = Stage(Build(context, target, [module])).Inputs[0];
        File.SetLastWriteTimeUtc(Source("Data/config.ini"), DateTime.UtcNow.AddHours(-2));
        var second = Stage(Build(context, target, [module])).Inputs[0];

        first.Digest.Should().NotBeNull();
        second.Digest.Should().NotBe(first.Digest!.Value, "the digest follows the time stamp, not the contents");
    }

    [Fact]
    public void Build_StagingWaitsForPreBuildSteps()
    {
        var context = CreateContext();
        var module = CreateModule(context);
        var target = new TestTarget(context) { UseUnityBuild = false };
        target.RuntimeDependencies.AddFile("Generated/config.ini");
        target.PreBuildSteps.Add(new BuildStep
        {
            Description = "Generate config",
            Command = "generate",
            Outputs = [Source("Generated/config.ini")]
        });

        var stage = Stage(Build(context, target, [module]));

        stage.Dependencies.Should().Contain(action => action.Description == "Generate config");
    }

    private IReadOnlyList<StagedFile> Resolve(RuntimeDependencyList dependencies) =>
        RuntimeFileStaging.Resolve(Owned(("Module", dependencies)), _root, Output);

    private static IEnumerable<(string Owner, RuntimeFile File)> Owned(params (string Owner, RuntimeDependencyList List)[] lists) =>
        lists.SelectMany(entry => entry.List.Files.Select(file => (entry.Owner, file)));

    private static BuildAction Stage(ActionGraph graph) => graph.Actions.Single(action => action.Type == ActionType.Copy);

    private string Source(string relative) => Path.GetFullPath(Path.Combine(_root, relative));

    private string Relative(string destination) => Path.GetRelativePath(Output, destination);

    private void WriteFile(string relative, string content = "data")
    {
        var path = Source(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private BuildContext CreateContext() => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Output
    };

    private TestModule CreateModule(BuildContext context)
    {
        WriteFile("Source/Main.cpp", "int main() { return 0; }\n");
        return new TestModule(context) { SourceDirectory = "Source", PCHUsage = PCHUsage.NoPCHs, UseUnityBuild = false };
    }

    private static ActionGraph Build(BuildContext context, TargetRules target, IReadOnlyList<ModuleRules> modules) =>
        new ActionGraphBuilder(context, CreateToolchain(), new Sha256DigestCalculator()).Build(target, modules);

    private static IToolchain CreateToolchain()
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new MsvcCommandBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-compiler");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-linker");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return toolchain.Object;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);

    private sealed class ImportedModule(BuildContext context) : ModuleRules(context);

    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
