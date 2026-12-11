// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Platforms.Android;
using PlasmaBuild.Platforms.Apple;
using PlasmaBuild.Platforms.Unix;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Clang and GCC toolchain behaviour on Unix hosts and for targets built with them.
/// </summary>
public sealed class UnixToolchainTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildUnixToolchain-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Gcc_PrecompiledHeader_IsAGchThatConsumersFindBeforeTheRealHeader()
    {
        var context = new BuildContext
        {
            Platform = TargetPlatform.Linux,
            Architecture = TargetArchitecture.X64,
            Configuration = BuildConfiguration.Development,
            ProjectRoot = _root,
            OutputDirectory = Path.Combine(_root, "Binaries"),
            IntermediateDirectory = Path.Combine(_root, "Intermediate")
        };
        var source = Path.Combine(_root, "Source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "Pch.h"), "#pragma once\n#include <vector>\n");
        File.WriteAllText(Path.Combine(source, "Main.cpp"), "int main() { return 0; }\n");
        var module = new GraphModule(context)
        {
            SourceDirectory = "Source",
            PCHUsage = PCHUsage.UseExplicitOrShared,
            PrecompiledHeaderFile = "Pch.h"
        };
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new UnixCommandBuilder { IsGcc = true });
        toolchain.SetupGet(value => value.CompilerPath).Returns("g++");
        toolchain.SetupGet(value => value.LinkerPath).Returns("g++");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".o");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns("");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());

        var graph = new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(new GraphTarget(context), [module]);

        var pch = graph.Actions.Single(action => action.Type == ActionType.GeneratePCH);
        var gch = pch.Outputs.Single().Path;
        Path.GetFileName(gch).Should().Be("Pch.h.gch");
        ReadArguments(pch).Should().Contain($"-o \"{gch}\"").And.Contain("-x c++-header");

        var compile = ReadArguments(graph.Actions.Single(action => action.Type == ActionType.Compile))
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).ToList();
        var pchInclude = compile.IndexOf($"-I\"{Path.GetDirectoryName(gch)}\"");
        pchInclude.Should().BeGreaterThanOrEqualTo(0);
        pchInclude.Should().BeLessThan(compile.IndexOf($"-I\"{source}\""), "GCC must look for the .gch before the real header");
        compile.Should().Contain("-Winvalid-pch -include \"Pch.h\"");
    }

    private static string ReadArguments(BuildAction action) =>
        File.ReadAllText(action.Inputs.Single(input => input.Path.EndsWith(".rsp", StringComparison.Ordinal)).Path);

    private sealed class GraphModule(BuildContext context) : ModuleRules(context);
    private sealed class GraphTarget(BuildContext context) : TargetRules(context);

    private static readonly ResponseFileQuoting HostQuoting =
        OperatingSystem.IsWindows() ? ResponseFileQuoting.Windows : ResponseFileQuoting.Gnu;

    [Fact]
    public void ResponseFileQuoting_FollowsTheHostNotTheTarget()
    {
        var sdk = new SDKInfo { Version = "1", InstallPath = "/sdk" };

        ResponseFileFormatter.HostQuoting.Should().Be(HostQuoting);
        new ClangCommandBuilder().ResponseFileQuoting.Should().Be(HostQuoting);
        new AndroidNdkToolchain(sdk, TargetArchitecture.ARM64).CommandBuilder.ResponseFileQuoting.Should().Be(HostQuoting);
        new AppleToolchain(sdk, TargetArchitecture.ARM64).CommandBuilder.ResponseFileQuoting.Should().Be(HostQuoting);
        new UnixCommandBuilder().ResponseFileQuoting.Should().Be(HostQuoting);
        new MacCommandBuilder().ResponseFileQuoting.Should().Be(HostQuoting);
        new MsvcCommandBuilder().As<IToolCommandBuilder>().ResponseFileQuoting.Should().Be(ResponseFileQuoting.Windows);
    }

    [Theory]
    [InlineData(WarningLevel.Off, new[] { "-w" })]
    [InlineData(WarningLevel.Level1, new string[0])]
    [InlineData(WarningLevel.Level2, new[] { "-Wall" })]
    [InlineData(WarningLevel.Level3, new[] { "-Wall" })]
    [InlineData(WarningLevel.Level4, new[] { "-Wall", "-Wextra" })]
    [InlineData(WarningLevel.EnableAll, new[] { "-Wall", "-Wextra", "-Wpedantic" })]
    public void Clang_WarningLevel_MapsToWarningFlags(WarningLevel level, string[] expected)
    {
        var request = new CompileRequest
        {
            SourceFile = "Main.cpp",
            OutputFile = "Main.o",
            Configuration = BuildConfiguration.Debug,
            WarningLevel = level,
            TreatWarningsAsErrors = true
        };

        foreach (var builder in new ClangCommandBuilder[] { new(), new UnixCommandBuilder { IsGcc = true }, new MacCommandBuilder() })
        {
            var arguments = builder.BuildCompileArguments(request, "Main.o.d");
            arguments.Where(argument => argument is "-w" || argument.StartsWith("-W", StringComparison.Ordinal) && argument != "-Werror")
                .Should().Equal(expected);
            arguments.Should().Contain("-Werror");
        }
    }
}
