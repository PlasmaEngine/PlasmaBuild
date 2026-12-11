// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Platforms.Android;
using PlasmaBuild.Platforms.Apple;
using PlasmaBuild.Platforms.Unix;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// The flags each build configuration gets from the command builders.
/// </summary>
public sealed class ConfigurationFlagsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildConfigurationFlags-{Guid.NewGuid():N}");

    private static CompileRequest Compile(BuildConfiguration configuration, string source = "Main.cpp", CodeGenerationSettings? settings = null) => new()
    {
        SourceFile = source,
        OutputFile = source + ".o",
        Configuration = configuration,
        CodeGeneration = settings ?? CodeGenerationSettings.Default
    };

    private static LinkRequest Link(BuildConfiguration configuration, bool incremental = true, bool debugInfo = true) => new()
    {
        ObjectFiles = ["Main.obj"],
        OutputFile = "Binaries/App.exe",
        OutputType = TargetType.Executable,
        Configuration = configuration,
        IncrementalLinking = incremental,
        GenerateDebugInfo = debugInfo
    };

    [Theory]
    [InlineData(BuildConfiguration.Debug, false)]
    [InlineData(BuildConfiguration.Development, false)]
    [InlineData(BuildConfiguration.Release, true)]
    [InlineData(BuildConfiguration.Shipping, true)]
    public void NDebug_IsDefinedForReleaseAndShippingOnly(BuildConfiguration configuration, bool defined)
    {
        new MsvcCommandBuilder().BuildCompileArguments(Compile(configuration), "deps.json")
            .Contains("/DNDEBUG").Should().Be(defined);
        new ClangCommandBuilder().BuildCompileArguments(Compile(configuration), "Main.o.d")
            .Contains("-DNDEBUG").Should().Be(defined);
    }

    [Fact]
    public void NDebug_ComesBeforePlatformAndModuleDefinitions()
    {
        var builder = new ClangCommandBuilder();
        builder.PlatformDefinitions.Add("PLATFORM=1");
        var request = new CompileRequest
        {
            SourceFile = "Main.cpp",
            OutputFile = "Main.o",
            Configuration = BuildConfiguration.Shipping,
            Definitions = ["MODULE=1"]
        };

        builder.BuildCompileArguments(request, "Main.o.d").Should().ContainInOrder("-DNDEBUG", "-DPLATFORM=1", "-DMODULE=1");
    }

    [Theory]
    [InlineData(BuildConfiguration.Debug, true, "/INCREMENTAL", false)]
    [InlineData(BuildConfiguration.Debug, false, "/INCREMENTAL:NO", false)]
    [InlineData(BuildConfiguration.Development, true, "/INCREMENTAL", false)]
    [InlineData(BuildConfiguration.Development, false, "/INCREMENTAL:NO", true)]
    [InlineData(BuildConfiguration.Release, true, "/INCREMENTAL:NO", true)]
    [InlineData(BuildConfiguration.Shipping, true, "/INCREMENTAL:NO", true)]
    public void Msvc_Link_ReleaseIsNonIncrementalAndOptimisedLinksRemoveUnreferencedCode(
        BuildConfiguration configuration, bool incremental, string expectedIncremental, bool optimisedLink)
    {
        var arguments = new MsvcCommandBuilder().BuildLinkArguments(Link(configuration, incremental));

        arguments.Should().Contain(expectedIncremental);
        arguments.Contains("/OPT:REF").Should().Be(optimisedLink);
        arguments.Contains("/OPT:ICF").Should().Be(optimisedLink);
    }

    [Theory]
    [InlineData(TargetArchitecture.X64, "/MACHINE:X64")]
    [InlineData(TargetArchitecture.X86, "/MACHINE:X86")]
    [InlineData(TargetArchitecture.ARM64, "/MACHINE:ARM64")]
    public void Msvc_Link_AddsMachineAndSecurityFlags(TargetArchitecture architecture, string machine)
    {
        var arguments = new MsvcCommandBuilder { Architecture = architecture }.BuildLinkArguments(Link(BuildConfiguration.Debug));

        arguments.Should().Contain(machine).And.Contain("/DYNAMICBASE").And.Contain("/NXCOMPAT");
    }

    [Fact]
    public void Msvc_Link_WithoutArchitectureLetsTheLinkerInferTheMachine()
    {
        new MsvcCommandBuilder().BuildLinkArguments(Link(BuildConfiguration.Debug))
            .Should().NotContain(argument => argument.StartsWith("/MACHINE", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(BuildConfiguration.Debug, true)]
    [InlineData(BuildConfiguration.Development, true)]
    [InlineData(BuildConfiguration.Shipping, false)]
    public void Clang_FramePointers_AreKeptForDebugAndDevelopment(BuildConfiguration configuration, bool kept)
    {
        new ClangCommandBuilder().BuildCompileArguments(Compile(configuration), "Main.o.d")
            .Contains("-fno-omit-frame-pointer").Should().Be(kept);
    }

    [Fact]
    public void Clang_HiddenVisibility_IsOptIn()
    {
        var builder = new ClangCommandBuilder();
        var hidden = new CodeGenerationSettings { HideSymbolsByDefault = true };

        builder.BuildCompileArguments(Compile(BuildConfiguration.Development), "Main.o.d")
            .Should().NotContain(argument => argument.StartsWith("-fvisibility", StringComparison.Ordinal));
        builder.BuildCompileArguments(Compile(BuildConfiguration.Development, settings: hidden), "Main.o.d")
            .Should().Contain("-fvisibility=hidden").And.Contain("-fvisibility-inlines-hidden");
        // The inline variant is a C++ option; GCC warns about it for C.
        builder.BuildCompileArguments(Compile(BuildConfiguration.Development, "Legacy.c", hidden), "Legacy.c.o.d")
            .Should().Contain("-fvisibility=hidden").And.NotContain("-fvisibility-inlines-hidden");
    }

    [Fact]
    public void Clang_Link_NamesALibraryOnceWhenAModuleAndThePlatformBothAddIt()
    {
        var builder = new ClangCommandBuilder();
        builder.PlatformLibraries.Add("log");

        var arguments = builder.BuildLinkArguments(new LinkRequest
        {
            ObjectFiles = ["Main.o"],
            OutputFile = "libApp.so",
            OutputType = TargetType.SharedLibrary,
            Configuration = BuildConfiguration.Debug,
            SystemLibraries = ["log", "m"]
        });

        arguments.Count(argument => argument == "-llog").Should().Be(1);
        arguments.Should().Contain("-lm");
    }

    [Theory]
    [InlineData(BuildConfiguration.Shipping, false, true)]
    [InlineData(BuildConfiguration.Shipping, true, false)]
    [InlineData(BuildConfiguration.Development, false, false)]
    public void Unix_Link_StripsReleaseBinariesWithoutDebugInfo(BuildConfiguration configuration, bool debugInfo, bool stripped)
    {
        new UnixCommandBuilder().BuildLinkArguments(Link(configuration, debugInfo: debugInfo))
            .Contains("-s").Should().Be(stripped);
    }

    [Theory]
    [InlineData(BuildConfiguration.Debug, false, false)]
    [InlineData(BuildConfiguration.Development, false, false)]
    [InlineData(BuildConfiguration.Release, false, true)]
    [InlineData(BuildConfiguration.Shipping, false, true)]
    [InlineData(BuildConfiguration.Shipping, true, true)]
    public void Unix_ReleaseBuildsRemoveUnreferencedCode(BuildConfiguration configuration, bool isGcc, bool removed)
    {
        var builder = new UnixCommandBuilder { IsGcc = isGcc };

        var compile = builder.BuildCompileArguments(Compile(configuration), "Main.cpp.o.d");
        var precompiledHeader = builder.BuildCompileArguments(new CompileRequest
        {
            SourceFile = "Pch.h",
            OutputFile = "Pch.h.gch",
            Configuration = configuration,
            CodeGeneration = CodeGenerationSettings.Default,
            CreatePrecompiledHeader = true
        }, "Pch.h.gch.d");
        var link = builder.BuildLinkArguments(Link(configuration));

        compile.Contains("-ffunction-sections").Should().Be(removed);
        compile.Contains("-fdata-sections").Should().Be(removed);
        precompiledHeader.Contains("-ffunction-sections").Should().Be(removed);
        precompiledHeader.Contains("-fdata-sections").Should().Be(removed);
        link.Contains("-Wl,--gc-sections").Should().Be(removed);
    }

    [Theory]
    [InlineData(BuildConfiguration.Development, false)]
    [InlineData(BuildConfiguration.Release, true)]
    [InlineData(BuildConfiguration.Shipping, true)]
    public void Mac_Link_DeadStripsReleaseBinaries(BuildConfiguration configuration, bool deadStripped)
    {
        var arguments = new MacCommandBuilder().BuildLinkArguments(Link(configuration));

        arguments.Contains("-Wl,-dead_strip").Should().Be(deadStripped);
        arguments.Contains("-Wl,-x").Should().Be(deadStripped);
    }

    [Fact]
    public void Android_AddsTheNdkDefinitionsLibrariesAndSectionGarbageCollection()
    {
        var toolchain = new AndroidNdkToolchain(new SDKInfo { Version = "27", InstallPath = "/ndk" }, TargetArchitecture.ARM64);

        var compile = toolchain.CommandBuilder.BuildCompileArguments(Compile(BuildConfiguration.Development), "Main.o.d");
        var link = toolchain.CommandBuilder.BuildLinkArguments(new LinkRequest
        {
            ObjectFiles = ["Main.o"],
            OutputFile = "libApp.so",
            OutputType = TargetType.SharedLibrary,
            Configuration = BuildConfiguration.Development
        });

        compile.Should().Contain("-DANDROID").And.Contain($"-DANDROID_API={AndroidNdkToolchain.DefaultApiLevel}")
            .And.Contain("-ffunction-sections").And.Contain("-fdata-sections");
        link.Should().Contain("-llog").And.Contain("-landroid").And.Contain("-Wl,--gc-sections");
    }

    [Fact]
    public void TargetSettings_CombineWithTheBuildWideSettings()
    {
        var context = CreateContext(CodeGenerationSettings.Default);
        new TestTarget(context).GetCodeGenerationSettings().HideSymbolsByDefault.Should().BeFalse();
        new TestTarget(context) { HideSymbolsByDefault = true }.GetCodeGenerationSettings().HideSymbolsByDefault.Should().BeTrue();

        var buildWide = CreateContext(new CodeGenerationSettings { HideSymbolsByDefault = true });
        new TestTarget(buildWide).GetCodeGenerationSettings().HideSymbolsByDefault.Should().BeTrue();
    }

    [Fact]
    public void Graph_PassesTheTargetSettingsToCompileAndLinkRequests()
    {
        var context = CreateContext(CodeGenerationSettings.Default, BuildConfiguration.Shipping);
        var target = new TestTarget(context) { HideSymbolsByDefault = true, UsePCHFiles = false };

        var graph = BuildGraph(context, target, new ClangCommandBuilder());

        var compile = ReadArguments(graph.Actions.Single(action => action.Type == ActionType.Compile));
        compile.Should().Contain("-fvisibility=hidden").And.Contain("-DNDEBUG");
    }

    private BuildContext CreateContext(CodeGenerationSettings settings, BuildConfiguration configuration = BuildConfiguration.Development) => new()
    {
        Platform = TargetPlatform.Linux,
        Architecture = TargetArchitecture.X64,
        Configuration = configuration,
        ProjectRoot = _root,
        OutputDirectory = Path.Combine(_root, "Binaries"),
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        CodeGeneration = settings
    };

    private ActionGraph BuildGraph(BuildContext context, TargetRules target, IToolCommandBuilder commands)
    {
        var source = Path.Combine(_root, "Source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "Main.cpp"), "int main() { return 0; }\n");
        var module = new TestModule(context) { SourceDirectory = "Source" };

        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(commands);
        toolchain.SetupGet(value => value.CompilerPath).Returns("clang++");
        toolchain.SetupGet(value => value.LinkerPath).Returns("clang++");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".o");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns("");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(target, [module]);
    }

    private static string ReadArguments(BuildAction action) =>
        File.ReadAllText(action.Inputs.Single(input => input.Path.EndsWith(".rsp", StringComparison.Ordinal)).Path);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);
    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
