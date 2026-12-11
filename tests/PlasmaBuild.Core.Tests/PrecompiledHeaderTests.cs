using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

public sealed class PrecompiledHeaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildPchTests-{Guid.NewGuid():N}");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_UsesDeclaredHeaderAndMatchingFlags(bool explicitHeader)
    {
        var context = CreateContext();
        var module = CreateModule(context);
        if (explicitHeader)
        {
            module.PrecompiledHeaderFile = "Pch.h";
            module.SharedPCHHeaderFile = "Unused.h";
        }
        module.OptimizeCode = OptimizationLevel.Shipping;
        module.EnableRTTI = false;
        module.EnableExceptions = false;
        module.AdditionalCompilerFlags.Add("/bigobj");
        var target = new TestTarget(context) { GenerateDebugInfo = false };

        var graph = Build(context, module, target);
        var pch = graph.Actions.Single(action => action.Type == ActionType.GeneratePCH);
        var cpp = graph.Actions.Single(action => action.Description == "Compile Main.cpp");
        var c = graph.Actions.Single(action => action.Description == "Compile Helper.c");
        var header = Path.Combine(_root, "Source", "Pch.h");
        var pchPath = pch.Outputs.Single(output => output.Path.EndsWith(".pch")).Path;
        var pchObject = pch.Outputs.Single(output => output.Path.EndsWith(".obj")).Path;

        var createArguments = ReadArguments(pch);
        var useArguments = ReadArguments(cpp);
        createArguments.Should().Contain($"/Yc\"{header}\"").And.Contain($"/Fp\"{pchPath}\"");
        createArguments.Should().Contain($"/Fo\"{pchObject}\"").And.NotContain($"/Fo\"{pchPath}\"");
        useArguments.Should().Contain($"/Yu\"{header}\"").And.Contain($"/Fp\"{pchPath}\"");
        foreach (var arguments in new[] { createArguments, useArguments })
        {
            arguments.Should().Contain($"/FI\"{header}\"").And.Contain("/O2").And.Contain("/GR-").And.Contain("/bigobj");
            arguments.Should().NotContain("/EHsc").And.NotContain("/Zi").And.NotContain("/Z7");
        }
        cpp.Dependencies.Should().Contain(pch);
        c.Dependencies.Should().NotContain(pch);
        ReadArguments(c).Should().NotContain("/Yu").And.NotContain("/Fp");
        var link = graph.Actions.Single(action => action.Type == ActionType.Link);
        link.Dependencies.Should().Contain(pch);
        link.Inputs.Should().Contain(input => input.Path == pchObject);
        ReadArguments(link).Should().Contain(pchObject);
    }

    [Theory]
    [InlineData(false, true, PCHUsage.UseExplicitOrShared)]
    [InlineData(true, false, PCHUsage.UseExplicitOrShared)]
    [InlineData(true, true, PCHUsage.None)]
    [InlineData(true, true, PCHUsage.NoPCHs)]
    public void Build_RespectsPchDisableSettings(bool contextEnabled, bool targetEnabled, PCHUsage usage)
    {
        var context = CreateContext(contextEnabled);
        var module = CreateModule(context);
        module.PCHUsage = usage;
        var target = new TestTarget(context) { UsePCHFiles = targetEnabled };

        var graph = Build(context, module, target);

        graph.Actions.Should().NotContain(action => action.Type == ActionType.GeneratePCH);
        graph.Actions.Where(action => action.Type == ActionType.Compile)
            .Should().OnlyContain(action => !ReadArguments(action).Contains("/Yu"));
    }

    [Fact]
    public void Build_COnlyModule_DoesNotGenerateCppPch()
    {
        var context = CreateContext();
        var module = CreateModule(context);
        File.Delete(Path.Combine(_root, "Source", "Main.cpp"));

        Build(context, module, new TestTarget(context)).Actions
            .Should().NotContain(action => action.Type == ActionType.GeneratePCH);
    }

    [Fact]
    public void Build_ClangPch_UsesHeaderAsInputWithoutMsvcObject()
    {
        var context = CreateContext();
        var module = CreateModule(context);
        var graph = Build(context, module, new TestTarget(context), new ClangCommandBuilder());
        var pch = graph.Actions.Single(action => action.Type == ActionType.GeneratePCH);

        pch.Outputs.Should().ContainSingle().Which.Path.Should().EndWith(".pch");
        ReadArguments(pch).Should().Contain("-x c++-header").And.Contain(Path.Combine(_root, "Source", "Pch.h"));
        ReadArguments(graph.Actions.Single(action => action.Description == "Compile Main.cpp"))
            .Should().Contain("-include-pch");
        ReadArguments(graph.Actions.Single(action => action.Description == "Compile Helper.c"))
            .Should().NotContain("-include-pch");
    }

    [Fact]
    public void Build_UnchangedPchWrapperAndCommands_PreserveTimestamps()
    {
        var context = CreateContext();
        var module = CreateModule(context);
        var target = new TestTarget(context);
        Build(context, module, target);
        var generatedFiles = Directory.GetFiles(context.IntermediateDirectory, "*", SearchOption.AllDirectories);
        var timestamp = DateTime.UtcNow.AddMinutes(-5);
        foreach (var path in generatedFiles) File.SetLastWriteTimeUtc(path, timestamp);

        Build(context, module, target);

        foreach (var path in generatedFiles) File.GetLastWriteTimeUtc(path).Should().Be(timestamp);
    }

    [Fact]
    public void Msvc_PchCreationAndConsumption_EmbedDebugInfoWithoutSharedPdb()
    {
        var context = CreateContext();
        var module = CreateModule(context);
        var graph = Build(context, module, new TestTarget(context));
        foreach (var action in graph.Actions.Where(action => action.Type == ActionType.GeneratePCH || action.Description == "Compile Main.cpp"))
        {
            ReadArguments(action).Should().Contain("/Z7").And.NotContain("/Zi").And.NotContain("/Fd");
        }
    }

    private BuildContext CreateContext(bool usePch = true) => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries"),
        UsePCH = usePch
    };

    private TestModule CreateModule(BuildContext context)
    {
        var source = Path.Combine(_root, "Source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "Pch.h"), "#pragma once\n#include <vector>\n");
        File.WriteAllText(Path.Combine(source, "Main.cpp"), "int main() { return 0; }\n");
        File.WriteAllText(Path.Combine(source, "Helper.c"), "int helper(void) { return 0; }\n");
        return new TestModule(context)
        {
            SourceDirectory = "Source",
            PCHUsage = PCHUsage.UseExplicitOrShared,
            SharedPCHHeaderFile = "Pch.h"
        };
    }

    private static ActionGraph Build(BuildContext context, ModuleRules module, TargetRules target, IToolCommandBuilder? commands = null)
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(commands ?? new MsvcCommandBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-cl.exe");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-link.exe");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(target, [module]);
    }

    private static string ReadArguments(BuildAction action) => File.ReadAllText(action.Inputs.Single(input => input.Path.EndsWith(".rsp")).Path);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);
    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
