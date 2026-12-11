// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Platforms.Unix;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Sanitizers, link-time optimization, profile-guided optimization and coverage.
/// </summary>
public sealed class CodeGenerationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCodeGeneration-{Guid.NewGuid():N}");

    private static CompileRequest Compile(CodeGenerationSettings settings, BuildConfiguration configuration = BuildConfiguration.Development) => new()
    {
        SourceFile = "Main.cpp",
        OutputFile = "Main.o",
        Configuration = configuration,
        CodeGeneration = settings
    };

    private static LinkRequest Link(CodeGenerationSettings settings, BuildConfiguration configuration = BuildConfiguration.Development) => new()
    {
        ObjectFiles = ["Main.o"],
        OutputFile = "App",
        OutputType = TargetType.Executable,
        Configuration = configuration,
        CodeGeneration = settings
    };

    [Fact]
    public void Validate_RejectsAddressWithThreadSanitizer()
    {
        new CodeGenerationSettings { Sanitizers = Sanitizers.Address | Sanitizers.Thread }.Validate()
            .Should().ContainSingle().Which.Should().Contain("address and thread");
        new CodeGenerationSettings { Sanitizers = Sanitizers.Address | Sanitizers.Undefined }.Validate().Should().BeEmpty();
    }

    [Fact]
    public void Validate_RejectsProfileUseWithoutProfileAndCoverageWithProfiling()
    {
        new CodeGenerationSettings { ProfileGuidedOptimization = ProfileGuidedOptimization.Use }.Validate()
            .Should().ContainSingle().Which.Should().Contain("--pgo use=<path>");
        new CodeGenerationSettings { ProfileGuidedOptimization = ProfileGuidedOptimization.Generate, Coverage = true }.Validate()
            .Should().ContainSingle().Which.Should().Contain("cannot be combined");
    }

    [Fact]
    public void Clang_LinkTimeOptimization_IsThinLtoAtCompileAndLink()
    {
        var settings = new CodeGenerationSettings { LinkTimeOptimization = true };
        var builder = new ClangCommandBuilder();

        builder.BuildCompileArguments(Compile(settings), "Main.o.d").Should().Contain("-flto=thin");
        builder.BuildLinkArguments(Link(settings)).Should().Contain("-flto=thin");
        builder.BuildLinkArguments(Link(CodeGenerationSettings.Default)).Should().NotContain(argument => argument.StartsWith("-flto", StringComparison.Ordinal));
    }

    [Fact]
    public void Clang_Sanitizers_AreAppliedAtCompileAndLinkWithFramePointers()
    {
        var settings = new CodeGenerationSettings { Sanitizers = Sanitizers.Address | Sanitizers.Undefined };
        var builder = new ClangCommandBuilder();

        var compile = builder.BuildCompileArguments(Compile(settings, BuildConfiguration.Shipping), "Main.o.d");
        compile.Should().Contain("-fsanitize=address,undefined").And.Contain("-fno-omit-frame-pointer");
        builder.BuildLinkArguments(Link(settings)).Should().Contain("-fsanitize=address,undefined");
        builder.BuildLinkArguments(Link(new CodeGenerationSettings { Sanitizers = Sanitizers.Thread })).Should().Contain("-fsanitize=thread");
    }

    [Fact]
    public void Clang_ProfileGuidedOptimization_InstrumentsOrUsesTheProfile()
    {
        var builder = new ClangCommandBuilder();
        var generate = new CodeGenerationSettings { ProfileGuidedOptimization = ProfileGuidedOptimization.Generate };
        var generateInto = generate with { ProfilePath = "/profiles" };
        var use = new CodeGenerationSettings { ProfileGuidedOptimization = ProfileGuidedOptimization.Use, ProfilePath = "/profiles/App.profdata" };

        builder.BuildCompileArguments(Compile(generate), "Main.o.d").Should().Contain("-fprofile-generate");
        builder.BuildLinkArguments(Link(generate)).Should().Contain("-fprofile-generate");
        builder.BuildLinkArguments(Link(generateInto)).Should().Contain("-fprofile-generate=\"/profiles\"");
        builder.BuildCompileArguments(Compile(use), "Main.o.d").Should().Contain("-fprofile-use=\"/profiles/App.profdata\"");
        builder.BuildLinkArguments(Link(use)).Should().NotContain(argument => argument.StartsWith("-fprofile-use", StringComparison.Ordinal));
    }

    [Fact]
    public void Clang_Coverage_UsesSourceBasedCoverage()
    {
        var settings = new CodeGenerationSettings { Coverage = true };
        var builder = new ClangCommandBuilder();

        builder.BuildCompileArguments(Compile(settings), "Main.o.d").Should().Contain("-fprofile-instr-generate").And.Contain("-fcoverage-mapping");
        builder.BuildLinkArguments(Link(settings)).Should().Contain("-fprofile-instr-generate").And.NotContain("-fcoverage-mapping");
    }

    [Fact]
    public void Gcc_UsesItsOwnLtoAndCoverageFlags()
    {
        var settings = new CodeGenerationSettings { LinkTimeOptimization = true, Coverage = true };
        var builder = new UnixCommandBuilder { IsGcc = true };

        var compile = builder.BuildCompileArguments(Compile(settings), "Main.o.d");
        compile.Should().Contain("-flto=auto").And.Contain("--coverage").And.NotContain("-fcoverage-mapping");
        builder.BuildLinkArguments(Link(settings)).Should().Contain("-flto=auto").And.Contain("--coverage");
    }

    [Fact]
    public void Msvc_LinkTimeOptimization_CompilesWithGlAndLinksAndArchivesWithLtcg()
    {
        var settings = new CodeGenerationSettings { LinkTimeOptimization = true };
        var builder = new MsvcCommandBuilder();

        builder.BuildCompileArguments(Compile(settings), "deps.json").Should().Contain("/GL");
        var link = builder.BuildLinkArguments(Link(settings, BuildConfiguration.Development));
        link.Should().Contain("/LTCG").And.Contain("/INCREMENTAL:NO");
        builder.BuildArchiveArguments(new ArchiveRequest { ObjectFiles = ["A.obj"], OutputFile = "A.lib", CodeGeneration = settings })
            .Should().Contain("/LTCG");
        builder.BuildCompileArguments(Compile(CodeGenerationSettings.Default), "deps.json").Should().NotContain("/GL");
    }

    [Fact]
    public void Msvc_AddressSanitizer_CompilesWithFsanitizeAndLinksNonIncrementally()
    {
        var settings = new CodeGenerationSettings { Sanitizers = Sanitizers.Address };
        var builder = new MsvcCommandBuilder();

        builder.BuildCompileArguments(Compile(settings, BuildConfiguration.Debug), "deps.json").Should().Contain("/fsanitize=address");
        builder.BuildLinkArguments(Link(settings, BuildConfiguration.Debug)).Should().Contain("/INCREMENTAL:NO");
    }

    [Fact]
    public void Msvc_ProfileGuidedOptimization_GeneratesAndUsesPgdProfiles()
    {
        var builder = new MsvcCommandBuilder();
        var generate = new CodeGenerationSettings { ProfileGuidedOptimization = ProfileGuidedOptimization.Generate };
        var use = new CodeGenerationSettings { ProfileGuidedOptimization = ProfileGuidedOptimization.Use, ProfilePath = @"C:\Profiles\App.pgd" };

        builder.BuildCompileArguments(Compile(generate), "deps.json").Should().Contain("/GL");
        builder.BuildLinkArguments(Link(generate)).Should().Contain("/LTCG").And.Contain("/GENPROFILE");
        builder.BuildLinkArguments(Link(generate with { ProfilePath = @"C:\Profiles\App.pgd" }))
            .Should().Contain("/GENPROFILE:PGD=\"C:\\Profiles\\App.pgd\"");
        builder.BuildLinkArguments(Link(use)).Should().Contain("/LTCG").And.Contain("/USEPROFILE:PGD=\"C:\\Profiles\\App.pgd\"");
    }

    [Fact]
    public void Msvc_ReportsCoverageAndNonAddressSanitizersAsUnsupported()
    {
        var builder = new MsvcCommandBuilder();

        builder.GetUnsupportedSettings(new CodeGenerationSettings { Coverage = true })
            .Should().ContainSingle().Which.Should().Contain("Code coverage is not supported by the MSVC toolchain");
        builder.GetUnsupportedSettings(new CodeGenerationSettings { Sanitizers = Sanitizers.Undefined | Sanitizers.Thread }).Should().HaveCount(2);
        builder.GetUnsupportedSettings(new CodeGenerationSettings { Sanitizers = Sanitizers.Address, LinkTimeOptimization = true }).Should().BeEmpty();
    }

    [Fact]
    public void TargetSettings_AddToTheBuildWideSettings()
    {
        var context = CreateContext(new CodeGenerationSettings { Sanitizers = Sanitizers.Undefined, Coverage = true });
        var target = new TestTarget(context) { Sanitizers = Sanitizers.Address, EnableLTO = true };

        var settings = target.GetCodeGenerationSettings();

        settings.Sanitizers.Should().Be(Sanitizers.Address | Sanitizers.Undefined);
        settings.LinkTimeOptimization.Should().BeTrue();
        settings.Coverage.Should().BeTrue();
    }

    [Fact]
    public void TargetSettings_BuildWideProfileStageReplacesTheTargetsAndPathsResolveFromTheProjectRoot()
    {
        var target = new TestTarget(CreateContext(CodeGenerationSettings.Default))
        {
            ProfileGuidedOptimization = ProfileGuidedOptimization.Use,
            ProfileGuidedOptimizationProfile = "Profiles/App.profdata"
        };
        target.GetCodeGenerationSettings().ProfilePath.Should().Be(Path.GetFullPath(Path.Combine(_root, "Profiles", "App.profdata")));

        var overridden = new TestTarget(CreateContext(new CodeGenerationSettings { ProfileGuidedOptimization = ProfileGuidedOptimization.Generate }))
        {
            ProfileGuidedOptimization = ProfileGuidedOptimization.Use,
            ProfileGuidedOptimizationProfile = "Profiles/App.profdata"
        };
        var settings = overridden.GetCodeGenerationSettings();
        settings.ProfileGuidedOptimization.Should().Be(ProfileGuidedOptimization.Generate);
        settings.ProfilePath.Should().BeNull();
    }

    [Fact]
    public void Graph_RejectsSettingsTheToolchainCannotBuild()
    {
        var context = CreateContext(CodeGenerationSettings.Default);
        var target = new TestTarget(context) { EnableCoverage = true };

        var build = () => BuildGraph(context, target, new MsvcCommandBuilder());

        build.Should().Throw<InvalidOperationException>().WithMessage("*'Test'*Code coverage is not supported*");
    }

    [Fact]
    public void Graph_RejectsInvalidTargetCombinations()
    {
        var context = CreateContext(CodeGenerationSettings.Default);
        var target = new TestTarget(context) { Sanitizers = Sanitizers.Address | Sanitizers.Thread };

        var build = () => BuildGraph(context, target, new ClangCommandBuilder());

        build.Should().Throw<InvalidOperationException>().WithMessage("*address and thread*");
    }

    [Fact]
    public void Graph_AppliesLinkTimeOptimizationToCompileAndLink()
    {
        var context = CreateContext(new CodeGenerationSettings { LinkTimeOptimization = true });
        var graph = BuildGraph(context, new TestTarget(context) { UsePCHFiles = false }, new ClangCommandBuilder());

        ReadArguments(graph.Actions.Single(action => action.Type == ActionType.Compile)).Should().Contain("-flto=thin");
        ReadArguments(graph.Actions.Single(action => action.Type == ActionType.Link)).Should().Contain("-flto=thin");
    }

    private BuildContext CreateContext(CodeGenerationSettings settings) => new()
    {
        Platform = TargetPlatform.Linux,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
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
        toolchain.SetupGet(value => value.CompilerPath).Returns("compiler");
        toolchain.SetupGet(value => value.LinkerPath).Returns("linker");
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
