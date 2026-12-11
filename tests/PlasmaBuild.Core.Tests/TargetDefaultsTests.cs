// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Target-wide defaults: compile settings a module does not set, and the job and distribution defaults of a build.
/// </summary>
public sealed class TargetDefaultsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTargetDefaultsTests-{Guid.NewGuid():N}");

    [Fact]
    public void ModuleLanguageSettings_UnsetModuleValues_UseTargetDefaults()
    {
        var context = CreateContext();
        var module = new TestModule(context);
        var target = new TestTarget(context)
        {
            DefaultCppStandard = CppStandard.Cpp17,
            DefaultWarningLevel = WarningLevel.Level3,
            DefaultTreatWarningsAsErrors = true
        };

        var settings = ModuleLanguageSettings.Resolve(module, target);

        settings.Should().Be(new ModuleLanguageSettings(CppStandard.Cpp17, WarningLevel.Level3, true));
        module.IsCppStandardSet.Should().BeFalse();
        module.IsWarningLevelSet.Should().BeFalse();
        module.IsTreatWarningsAsErrorsSet.Should().BeFalse();
    }

    [Fact]
    public void ModuleLanguageSettings_ExplicitModuleValues_WinOverTargetDefaults()
    {
        var context = CreateContext();
        var module = new TestModule(context)
        {
            CppStandard = CppStandard.Cpp20,
            WarningLevel = WarningLevel.Level4,
            TreatWarningsAsErrors = false
        };
        var target = new TestTarget(context)
        {
            DefaultCppStandard = CppStandard.Cpp17,
            DefaultWarningLevel = WarningLevel.Level1,
            DefaultTreatWarningsAsErrors = true
        };

        var settings = ModuleLanguageSettings.Resolve(module, target);

        settings.Should().Be(new ModuleLanguageSettings(CppStandard.Cpp20, WarningLevel.Level4, false),
            "values a rule sets, even ones equal to the built-in defaults, are kept");
        module.IsCppStandardSet.Should().BeTrue();
        module.IsWarningLevelSet.Should().BeTrue();
        module.IsTreatWarningsAsErrorsSet.Should().BeTrue();
    }

    [Fact]
    public void ModuleRules_UnsetValues_KeepTheirBuiltInDefaults()
    {
        var module = new TestModule(CreateContext());

        module.CppStandard.Should().Be(CppStandard.Cpp20);
        module.WarningLevel.Should().Be(WarningLevel.Level4);
        module.TreatWarningsAsErrors.Should().BeFalse();
    }

    [Fact]
    public void Build_ModuleWithoutCompileSettings_CompilesWithTargetDefaults()
    {
        var context = CreateContext();
        var target = new TestTarget(context)
        {
            UseUnityBuild = false,
            DefaultCppStandard = CppStandard.Cpp17,
            DefaultWarningLevel = WarningLevel.Level2,
            DefaultTreatWarningsAsErrors = true
        };

        var arguments = ReadArguments(Build(context, target, CreateModule(context)));

        arguments.Should().Contain("/std:c++17").And.Contain("/W2").And.Contain("/WX");
    }

    [Fact]
    public void Build_ModuleLanguageSettings_OverrideTargetDefaults()
    {
        var context = CreateContext();
        var target = new TestTarget(context)
        {
            UseUnityBuild = false,
            DefaultCppStandard = CppStandard.Cpp17,
            DefaultWarningLevel = WarningLevel.Level2,
            DefaultTreatWarningsAsErrors = true
        };
        var module = CreateModule(context);
        module.CppStandard = CppStandard.Cpp20;
        module.WarningLevel = WarningLevel.Level3;
        module.TreatWarningsAsErrors = false;

        var arguments = ReadArguments(Build(context, target, module));

        arguments.Should().Contain("/std:c++20").And.Contain("/W3").And.NotContain("/WX")
            .And.NotContain("/std:c++17").And.NotContain("/W2");
    }

    [Theory]
    [InlineData(null, null, 16, null)]
    [InlineData(6, null, 16, 6)]
    [InlineData(6, 2, 16, 6)]
    [InlineData(null, 4, 16, 4)]
    [InlineData(null, 64, 16, 16)]
    [InlineData(null, 0, 16, 1)]
    [InlineData(null, 4, 0, 1)]
    public void ResolveParallelJobs_TargetCapAppliesOnlyWithoutJobsOption(
        int? requestedJobs, int? maxParallelActions, int processorCount, int? expected)
    {
        var target = new TestTarget(CreateContext()) { MaxParallelActions = maxParallelActions };

        TargetExecutionDefaults.ResolveParallelJobs(requestedJobs, target, processorCount).Should().Be(expected);
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData(null, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    public void ResolveDistributedBuild_TargetSettingIsTheDefaultForDistributeOption(
        bool? requested, bool enableDistributedBuild, bool expected)
    {
        var target = new TestTarget(CreateContext()) { EnableDistributedBuild = enableDistributedBuild };

        TargetExecutionDefaults.ResolveDistributedBuild(requested, target).Should().Be(expected);
    }

    private BuildContext CreateContext() => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries")
    };

    private TestModule CreateModule(BuildContext context)
    {
        var source = Path.Combine(_root, "Source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "Main.cpp"), "int main() { return 0; }\n");
        return new TestModule(context) { SourceDirectory = "Source", PCHUsage = PCHUsage.NoPCHs, UseUnityBuild = false };
    }

    private static ActionGraph Build(BuildContext context, TargetRules target, ModuleRules module)
    {
        var commands = new MsvcCommandBuilder();
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(commands);
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-compiler");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-linker");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(target, [module]);
    }

    private static string ReadArguments(ActionGraph graph) =>
        File.ReadAllText(graph.Actions.Single(action => action.Description == "Compile Main.cpp")
            .Inputs.Single(input => input.Path.EndsWith(".rsp")).Path);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);

    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
