// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Platforms.Unix;
using PlasmaBuild.Platforms.Windows;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Assembly sources: MASM and armasm on Windows, the Clang or GCC driver elsewhere.
/// </summary>
public sealed class AssemblySourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildAssemblyTests-{Guid.NewGuid():N}");

    [Fact]
    public void MasmAssembler_BuildsArgumentsWithoutCDefinitions()
    {
        var arguments = new MasmAssembler("ml64.exe").BuildAssembleArguments(CreateRequest("/src/Fast.asm", "/obj/Fast.asm.obj"), null);

        arguments.Should().Equal("/nologo", "/c", "/Fo\"/obj/Fast.asm.obj\"", "/Zi", "/I\"/inc\"", "/DASM_FLAG=1", "/Ta\"/src/Fast.asm\"");
    }

    [Fact]
    public void MasmAssembler_X86_MarksSafeExceptionHandlers()
    {
        new MasmAssembler("ml.exe", safeExceptionHandlers: true)
            .BuildAssembleArguments(CreateRequest("/src/Fast.asm", "/obj/Fast.asm.obj"), null)
            .Should().Contain("/safeseh");
    }

    [Fact]
    public void ArmasmAssembler_BuildsArgumentsOnTheCommandLine()
    {
        var assembler = new ArmasmAssembler("armasm64.exe");

        var arguments = assembler.BuildAssembleArguments(CreateRequest("/src/Fast.asm", "/obj/Fast.asm.obj"), null);

        arguments.Should().Equal("-nologo", "-g", "-i \"/inc\"", "/DASM_FLAG=1", "\"/src/Fast.asm\"", "\"/obj/Fast.asm.obj\"");
        assembler.ResponseFileQuoting.Should().BeNull();
        assembler.GetDependencyFormat("/src/Fast.asm").Should().BeNull();
    }

    [Fact]
    public void ClangAssembler_PreprocessedSource_GetsDefinitionsAndDependencies()
    {
        var assembler = new ClangAssembler("clang++", new ClangCommandBuilder { TargetTriple = "aarch64-linux-android29" });

        var arguments = assembler.BuildAssembleArguments(CreateRequest("/src/Fast.S", "/obj/Fast.S.o"), "/obj/Fast.S.o.d");

        arguments.Should().ContainInOrder("--target=aarch64-linux-android29", "-c", "-o \"/obj/Fast.S.o\"",
            "-x assembler-with-cpp", "\"/src/Fast.S\"", "-MMD", "-MF \"/obj/Fast.S.o.d\"");
        arguments.Should().Contain(["-g", "-I\"/inc\"", "-DMODULE_DEFINE=1", "/DASM_FLAG=1"]);
        assembler.GetDependencyFormat("/src/Fast.S").Should().Be(CompilerDependencyFormat.Make);
    }

    [Fact]
    public void ClangAssembler_PlainSource_HasNoPreprocessorArguments()
    {
        var assembler = new ClangAssembler("clang++", new ClangCommandBuilder());

        var arguments = assembler.BuildAssembleArguments(CreateRequest("/src/Fast.s", "/obj/Fast.s.o"), null);

        arguments.Should().Contain("-x assembler").And.NotContain("-MMD").And.NotContain("-DMODULE_DEFINE=1");
        assembler.GetDependencyFormat("/src/Fast.s").Should().BeNull();
    }

    [Theory]
    [InlineData("Fast.S", true)]
    [InlineData("Fast.s", true)]
    [InlineData("Fast.asm", false)]
    [InlineData("Fast.cpp", false)]
    public void ClangAssembler_TakesGnuAssemblySources(string file, bool expected)
    {
        new ClangAssembler("clang++", new ClangCommandBuilder()).CanAssemble(file).Should().Be(expected);
    }

    [Fact]
    public void UnixCommandBuilder_Gcc_AssemblesWithoutTargetTriple()
    {
        new UnixCommandBuilder { IsGcc = true, TargetTriple = "x86_64-linux-gnu" }
            .BuildAssembleArguments(CreateRequest("/src/Fast.S", "/obj/Fast.S.o"), "/obj/Fast.S.o.d")
            .Should().NotContain(argument => argument.StartsWith("--target"));
    }

    [Theory]
    [InlineData(TargetArchitecture.X64, typeof(MasmAssembler), "ml64.exe")]
    [InlineData(TargetArchitecture.X86, typeof(MasmAssembler), "ml.exe")]
    [InlineData(TargetArchitecture.ARM64, typeof(ArmasmAssembler), "armasm64.exe")]
    public void MsvcToolchain_UsesTheAssemblerBesideTheCompiler(TargetArchitecture architecture, Type type, string tool)
    {
        var sdk = new SDKInfo
        {
            Version = "14.0",
            InstallPath = _root,
            AdditionalPaths = { ["VCToolsInstallDir"] = Path.Combine(_root, "VC") }
        };
        var toolchain = new MsvcToolchain(sdk, architecture);

        var assembler = toolchain.Assembler;

        assembler.Should().BeOfType(type);
        assembler!.ToolPath.Should().Be(Path.Combine(Path.GetDirectoryName(toolchain.CompilerPath)!, tool));
    }

    [Fact]
    public void ClangToolchain_AssemblesWithItsCompilerDriver()
    {
        var toolchain = new ClangToolchain(new SDKInfo { Version = "18", InstallPath = _root }, TargetPlatform.Linux, TargetArchitecture.X64);

        toolchain.Assembler.Should().BeOfType<ClangAssembler>().Which.ToolPath.Should().Be(toolchain.CompilerPath);
    }

    [Fact]
    public void Build_ListedSources_AssembleThoseTheToolchainTakes()
    {
        var context = CreateContext(TargetPlatform.Windows);
        var module = CreateModule(context);
        module.AssemblySources.AddRange(["x64/Fast.asm", "Unix/Fast.S"]);
        module.PrivateDefinitions.Add("MODULE_DEFINE=1");

        var graph = Build(context, module, CreateMasm());

        var assemble = graph.Actions.Single(action => action.Description.StartsWith("Assemble"));
        assemble.Description.Should().Be("Assemble Fast.asm");
        assemble.Type.Should().Be(ActionType.Compile);
        assemble.CanExecuteRemotely.Should().BeFalse();
        assemble.Outputs.Single().Path.Should().EndWith(Path.Combine("x64", "Fast.asm.obj"));
        var arguments = File.ReadAllText(assemble.Inputs.Single(input => input.Path.EndsWith(".assemble.rsp")).Path);
        arguments.Should().Contain("/Ta").And.NotContain("MODULE_DEFINE");
        graph.Actions.Single(action => action.Type == ActionType.Link).Inputs
            .Should().Contain(input => input.Path == assemble.Outputs.Single().Path);
    }

    [Fact]
    public void Build_SourcesInTheDirectory_AreCollectedOnlyWhenAskedFor()
    {
        var context = CreateContext(TargetPlatform.Windows);
        var module = CreateModule(context);

        Build(context, module, CreateMasm()).Actions.Should().NotContain(action => action.Description.StartsWith("Assemble"));

        module.CollectAssemblySources = true;
        var graph = Build(context, module, CreateMasm());

        graph.Actions.Where(action => action.Description.StartsWith("Assemble")).Select(action => action.Description)
            .Should().Equal(["Assemble Fast.asm"], "the Linux platform folder and the .S source are skipped");
    }

    [Fact]
    public void Build_UnchangedSourceWithoutDependencyFile_IsUpToDateOnceAssembled()
    {
        var context = CreateContext(TargetPlatform.Windows);
        var module = CreateModule(context);
        module.AssemblySources.Add("x64/Fast.asm");

        var first = StateInput(Build(context, module, CreateMasm()));
        first.ForceOutOfDate.Should().BeTrue();
        first.PendingContentState.Should().NotBeNull();
        File.WriteAllText(first.Path, first.PendingContentState);

        StateInput(Build(context, module, CreateMasm())).ForceOutOfDate.Should().BeFalse();

        File.WriteAllText(Path.Combine(_root, "Source", "x64", "Fast.asm"), "; changed\nEND\n");
        StateInput(Build(context, module, CreateMasm())).ForceOutOfDate.Should().BeTrue();
    }

    [Fact]
    public void Build_PreprocessedSource_TracksIncludesThroughTheDependencyFile()
    {
        var context = CreateContext(TargetPlatform.Linux);
        var module = CreateModule(context);
        module.AssemblySources.AddRange(["Unix/Fast.S", "x64/Fast.asm"]);
        var clang = new ClangAssembler("clang++", new ClangCommandBuilder());

        var assemble = Build(context, module, clang).Actions.Single(action => action.Description.StartsWith("Assemble"));

        assemble.Description.Should().Be("Assemble Fast.S");
        assemble.SuccessfulExecutionCallback.Should().NotBeNull();
        File.ReadAllText(assemble.Inputs.Single(input => input.Path.EndsWith(".assemble.rsp")).Path)
            .Should().Contain("-MMD").And.Contain("assembler-with-cpp");
    }

    [Fact]
    public void Build_MissingListedSource_Fails()
    {
        var context = CreateContext(TargetPlatform.Windows);
        var module = CreateModule(context);
        module.AssemblySources.Add("x64/Missing.asm");

        var act = () => Build(context, module, CreateMasm());

        act.Should().Throw<InvalidOperationException>().WithMessage("*'TestModule'*Missing.asm*does not exist*");
    }

    [Fact]
    public void Build_ToolchainWithoutAssembler_Fails()
    {
        var context = CreateContext(TargetPlatform.Windows);
        var module = CreateModule(context);
        module.AssemblySources.Add("x64/Fast.asm");

        var act = () => Build(context, module, assembler: null);

        act.Should().Throw<InvalidOperationException>().WithMessage("*'TestModule' has assembly sources*no assembler*");
    }

    [Fact]
    public void Build_MissingAssemblerTool_Fails()
    {
        var context = CreateContext(TargetPlatform.Windows);
        var module = CreateModule(context);
        module.AssemblySources.Add("x64/Fast.asm");

        var act = () => Build(context, module, new MasmAssembler(Path.Combine(_root, "missing", "ml64.exe")));

        act.Should().Throw<InvalidOperationException>().WithMessage("*assembler was not found*ml64.exe*");
    }

    private static AssembleRequest CreateRequest(string source, string output) => new()
    {
        SourceFile = source,
        OutputFile = output,
        Configuration = BuildConfiguration.Development,
        IncludePaths = ["/inc"],
        Definitions = ["MODULE_DEFINE=1"],
        AdditionalFlags = ["/DASM_FLAG=1"]
    };

    private MasmAssembler CreateMasm()
    {
        var tool = Path.Combine(_root, "Tools", "ml64.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(tool)!);
        File.WriteAllText(tool, "");
        return new MasmAssembler(tool);
    }

    private static FileItem StateInput(ActionGraph graph) =>
        graph.Actions.Single(action => action.Description.StartsWith("Assemble"))
            .Inputs.Single(input => input.Path.EndsWith(".inputs.state"));

    private BuildContext CreateContext(TargetPlatform platform) => new()
    {
        Platform = platform,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries")
    };

    private TestModule CreateModule(BuildContext context)
    {
        var source = Path.Combine(_root, "Source");
        foreach (var directory in new[] { "x64", "Unix", Path.Combine("Platforms", "Linux") })
            Directory.CreateDirectory(Path.Combine(source, directory));
        File.WriteAllText(Path.Combine(source, "Main.cpp"), "int main() { return 0; }\n");
        File.WriteAllText(Path.Combine(source, "x64", "Fast.asm"), "END\n");
        File.WriteAllText(Path.Combine(source, "Unix", "Fast.S"), ".text\n");
        File.WriteAllText(Path.Combine(source, "Platforms", "Linux", "Linux.asm"), "END\n");
        return new TestModule(context) { SourceDirectory = "Source", PCHUsage = PCHUsage.NoPCHs, UseUnityBuild = false };
    }

    private static ActionGraph Build(BuildContext context, ModuleRules module, IAssembler? assembler)
    {
        var windows = context.Platform == TargetPlatform.Windows;
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.Name).Returns("Test");
        toolchain.SetupGet(value => value.CommandBuilder).Returns(windows ? new MsvcCommandBuilder() : new ClangCommandBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-compiler");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-linker");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(windows ? ".obj" : ".o");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(windows ? ".exe" : "");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        toolchain.SetupGet(value => value.Assembler).Returns(assembler);
        var target = new TestTarget(context) { UseUnityBuild = false };
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(target, [module]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);

    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
