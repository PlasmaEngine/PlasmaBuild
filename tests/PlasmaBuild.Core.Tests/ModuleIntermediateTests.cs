using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Optimizations;

namespace PlasmaBuild.Core.Tests;

public sealed class ModuleIntermediateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaModuleIntermediateTests-{Guid.NewGuid():N}");

    [Fact]
    public void ModuleCompileSettings_EqualSettingsHashEqually_AndDifferencesAreListedPerSetting()
    {
        var first = ModuleCompileSettings.Create("Renderer",
            [("Definitions", ["A=1", "B=1"]), ("Optimization", ["Shipping"]), ("IncludePaths", ["x", "y"])]);
        var same = ModuleCompileSettings.Create("Renderer",
            [("Definitions", ["A=1", "B=1"]), ("Optimization", ["Shipping"]), ("IncludePaths", ["x", "y"])]);
        var other = ModuleCompileSettings.Create("Renderer",
            [("Definitions", ["A=1", "C=1"]), ("Optimization", ["Disabled"]), ("IncludePaths", ["y", "x"])]);

        same.Hash.Should().Be(first.Hash).And.MatchRegex("^[0-9a-f]{8}$");
        first.FolderName.Should().Be($"Renderer-{first.Hash}");
        other.Hash.Should().NotBe(first.Hash);
        first.DescribeDifferences(other, "Game", "Editor").Should().Equal(
            "Definitions: only 'Game' has B=1; only 'Editor' has C=1",
            "Optimization: Shipping in 'Game', Disabled in 'Editor'",
            "IncludePaths: same values in a different order");
        first.DescribeDifferences(same, "Game", "Editor").Should().BeEmpty();
    }

    [Fact]
    public void Build_TargetsWithTheSameModuleSettings_ShareItsObjectsButKeepTheirOwnTargetState()
    {
        var context = Context();
        var module = Module(context);
        var first = Build(context, module, new FirstTarget(context));
        var second = Build(context, module, new SecondTarget(context));

        var firstObjects = CompileOutputs(first);
        firstObjects.Should().NotBeEmpty().And.BeEquivalentTo(CompileOutputs(second));
        firstObjects.Should().OnlyContain(path =>
            path.StartsWith(Path.Combine(context.IntermediateDirectory, "Modules", "SharedModule-"), StringComparison.OrdinalIgnoreCase));
        LinkStates(first).Should().ContainSingle()
            .Which.Should().Contain(Path.Combine("Targets", "First"));
        LinkStates(second).Should().ContainSingle()
            .Which.Should().Contain(Path.Combine("Targets", "Second"));
        first.Actions.Select(action => action.Id).Intersect(second.Actions.Select(action => action.Id)).Should().BeEmpty();
    }

    [Fact]
    public void Build_TargetsWithDifferentModuleSettings_KeepSeparateObjects()
    {
        var context = Context();
        var module = Module(context);
        var second = new SecondTarget(context);
        second.GlobalDefinitions.Add("SECOND_TARGET=1");

        var first = Build(context, module, new FirstTarget(context));
        var other = Build(context, module, second);

        CompileOutputs(first).Intersect(CompileOutputs(other)).Should().BeEmpty();
    }

    [Fact]
    public void Build_TargetsWithDifferentLanguageDefaults_KeepSeparateObjects()
    {
        var context = Context();
        var module = Module(context);
        var second = new SecondTarget(context) { DefaultCppStandard = CppStandard.Cpp17 };

        var first = Build(context, module, new FirstTarget(context) { DefaultCppStandard = CppStandard.Cpp20 });
        var other = Build(context, module, second);

        CompileOutputs(first).Intersect(CompileOutputs(other)).Should().BeEmpty();
    }

    [Fact]
    public void Build_TargetsWithDifferentCodeGeneration_KeepSeparateObjects()
    {
        var context = Context();
        var module = Module(context);
        var second = new SecondTarget(context);
        second.WindowsSettings.StaticRuntimeLibrary = true;

        var first = Build(context, module, new FirstTarget(context));
        var other = Build(context, module, second);

        CompileOutputs(first).Intersect(CompileOutputs(other)).Should().BeEmpty();
    }

    [Fact]
    public void GetModuleIntermediateDirectories_ReturnsTheFoldersTheBuildUses()
    {
        var context = Context();
        var module = Module(context);
        var target = new FirstTarget(context) { UseAdaptiveUnityBuild = false };

        var directories = Builder(context).GetModuleIntermediateDirectories(target, [module], [module]);
        var graph = Build(context, module, target);

        var directory = directories.Should().ContainSingle().Subject;
        CompileOutputs(graph).Should().OnlyContain(path =>
            path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Build_SessionWarnsOnceWhenTargetsCompileAModuleWithDifferentSettings()
    {
        var context = Context();
        var module = Module(context);
        var ruleFile = Path.Combine(_root, "Source", "Shared.module.cs");
        module.RuleFilePath = ruleFile;
        var session = new GraphBuildSession(new Sha256DigestCalculator(), 2);
        var second = new SecondTarget(context) { GenerateDebugInfo = false };
        second.GlobalDefinitions.Add("SECOND_TARGET=1");
        var secondAgain = new SecondTarget(context) { GenerateDebugInfo = false };
        secondAgain.GlobalDefinitions.Add("SECOND_TARGET=1");

        var first = Build(context, module, new FirstTarget(context), session);
        var firstAgain = Build(context, module, new FirstTarget(context), session);
        var different = Build(context, module, second, session);
        var differentAgain = Build(context, module, secondAgain, session);

        first.Diagnostics.Should().BeEmpty();
        firstAgain.Diagnostics.Should().BeEmpty();
        differentAgain.Diagnostics.Should().BeEmpty();
        var diagnostic = different.Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Code.Should().Be(GraphDiagnostic.ModuleSettingsDiffer);
        diagnostic.File.Should().Be(ruleFile);
        diagnostic.Message.Should().Contain("Module 'SharedModule'")
            .And.Contain("targets 'First' and 'Second'")
            .And.Contain("Definitions: only 'Second' has SECOND_TARGET=1")
            .And.Contain("GenerateDebugInfo: True in 'First', False in 'Second'");
        diagnostic.ToString().Should().StartWith($"{ruleFile}: warning PB5201: ");
    }

    private static List<string> CompileOutputs(ActionGraph graph) => graph.Actions
        .Where(action => action.Type is ActionType.Compile or ActionType.GeneratePCH)
        .SelectMany(action => action.Outputs)
        .Select(output => output.Path)
        .ToList();

    private static List<string> LinkStates(ActionGraph graph) => graph.Actions
        .Where(action => action.Type is ActionType.Link or ActionType.Archive)
        .SelectMany(action => action.Inputs)
        .Select(input => input.Path)
        .Where(path => path.EndsWith(".inputs.state", StringComparison.Ordinal))
        .ToList();

    private BuildContext Context() => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries"),
        ParallelJobs = 2
    };

    private SharedModule Module(BuildContext context)
    {
        foreach (var source in new[] { "A.cpp", "B.cpp", "Pch.h" })
        {
            var path = Path.Combine(_root, "Source", source);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "// source");
        }

        return new SharedModule(context) { SourceDirectory = "Source", PrecompiledHeaderFile = "Pch.h" };
    }

    private static ActionGraphBuilder Builder(BuildContext context, GraphBuildSession? session = null)
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new MsvcCommandBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-cl.exe");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-link.exe");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator(), new UnityBuildGenerator(),
            isolateTargetIntermediates: true) { Session = session };
    }

    private static ActionGraph Build(BuildContext context, ModuleRules module, TargetRules target, GraphBuildSession? session = null)
    {
        target.UseAdaptiveUnityBuild = false;
        return Builder(context, session).Build(target, [module]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class SharedModule(BuildContext context) : ModuleRules(context);

    private sealed class FirstTarget(BuildContext context) : TargetRules(context);

    private sealed class SecondTarget(BuildContext context) : TargetRules(context);
}
