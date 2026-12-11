// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.RegularExpressions;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms.Android;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Command generation for the Android NDK toolchain, against a fake NDK location.
/// </summary>
public sealed partial class AndroidNdkToolchainTests : IDisposable
{
    private const string NdkVersion = "27.1.12297006";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildAndroidNdk-{Guid.NewGuid():N}");

    private string Ndk => Path.Combine(_root, "ndk", NdkVersion);

    private static string HostTag =>
        OperatingSystem.IsWindows() ? "windows-x86_64" :
        OperatingSystem.IsMacOS() ? "darwin-x86_64" :
        "linux-x86_64";

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Paths_PointIntoTheHostPrebuiltLlvmToolchain()
    {
        var toolchain = CreateToolchain(TargetArchitecture.ARM64);
        var prebuilt = Path.Combine(Ndk, "toolchains", "llvm", "prebuilt", HostTag);

        toolchain.CompilerPath.Should().Be(Path.Combine(prebuilt, "bin", OperatingSystem.IsWindows() ? "clang++.cmd" : "clang++"));
        toolchain.LinkerPath.Should().Be(toolchain.CompilerPath, "the compiler driver links");
        toolchain.ArchiverPath.Should().Be(Path.Combine(prebuilt, "bin", OperatingSystem.IsWindows() ? "llvm-ar.exe" : "llvm-ar"));
        toolchain.SysrootPath.Should().Be(Path.Combine(prebuilt, "sysroot"));
        toolchain.Version.Should().Be(NdkVersion);
        toolchain.Platform.Should().Be(TargetPlatform.Android);
        (toolchain.ObjectFileExtension, toolchain.StaticLibraryExtension, toolchain.SharedLibraryExtension, toolchain.ExecutableExtension)
            .Should().Be((".o", ".a", ".so", ""));
    }

    [Theory]
    [InlineData(TargetArchitecture.ARM64, "aarch64-linux-android29")]
    [InlineData(TargetArchitecture.ARMv7, "armv7a-linux-androideabi29")]
    [InlineData(TargetArchitecture.X64, "x86_64-linux-android29")]
    [InlineData(TargetArchitecture.X86, "i686-linux-android29")]
    public void CompileArguments_TargetTheArchitectureAtTheDefaultApiLevel(TargetArchitecture architecture, string triple)
    {
        var toolchain = CreateToolchain(architecture);

        var arguments = toolchain.CommandBuilder.BuildCompileArguments(Compile("/src/Main.cpp"), "/obj/Main.o.d");

        arguments.Should().Contain($"--target={triple}");
        arguments.Should().Contain($"--sysroot=\"{toolchain.SysrootPath}\"");
        arguments.Should().Contain("-fPIC");
        arguments.Should().Contain("-std=c++20");
        arguments.Should().Contain("-MMD");
    }

    [Fact]
    public void CompileArguments_UseTheRequestedApiLevel()
    {
        var toolchain = CreateToolchain(TargetArchitecture.ARM64, apiLevel: 34);

        toolchain.CommandBuilder.BuildCompileArguments(Compile("/src/Main.cpp"), "/obj/Main.o.d")
            .Should().Contain("--target=aarch64-linux-android34");
    }

    [Fact]
    public void CompileArguments_CompileCSourcesAsC()
    {
        var arguments = CreateToolchain(TargetArchitecture.ARM64).CommandBuilder.BuildCompileArguments(Compile("/src/Helper.c"), "/obj/Helper.o.d");

        arguments.Should().Contain("-x c");
        arguments.Should().Contain("-std=c17");
        arguments.Should().NotContain(argument => argument.StartsWith("-std=c++", StringComparison.Ordinal));
    }

    [Fact]
    public void LinkArguments_AlignSharedLibrariesFor16KbPages()
    {
        var arguments = CreateToolchain(TargetArchitecture.ARM64).CommandBuilder.BuildLinkArguments(new LinkRequest
        {
            OutputFile = "/bin/libGame.so",
            OutputType = TargetType.SharedLibrary,
            Configuration = BuildConfiguration.Shipping,
            ObjectFiles = ["/obj/Main.o"],
            SystemLibraries = ["log"]
        });

        arguments.Should().Contain("--target=aarch64-linux-android29");
        arguments.Should().Contain("-shared");
        arguments.Should().Contain("-Wl,-z,max-page-size=16384");
        arguments.Should().Contain("-Wl,-z,common-page-size=16384");
        arguments.Should().Contain("-llog");
        arguments.Should().Contain("\"/obj/Main.o\"");
    }

    [Fact]
    public void ArchiveArguments_UseLlvmArSyntax()
    {
        var arguments = CreateToolchain(TargetArchitecture.ARM64).CommandBuilder.BuildArchiveArguments(new ArchiveRequest
        {
            OutputFile = "/lib/libCore.a",
            ObjectFiles = ["/obj/a.o", "/obj/b.o"]
        });

        arguments.Should().Equal("rcs", "\"/lib/libCore.a\"", "\"/obj/a.o\"", "\"/obj/b.o\"");
    }

    [Theory]
    [InlineData(BuildConfiguration.Development)]
    [InlineData(BuildConfiguration.Shipping)]
    public void LinkArguments_AlignPagesFor16KbAndDropUnreferencedSections(BuildConfiguration configuration)
    {
        var arguments = CreateToolchain(TargetArchitecture.ARM64).CommandBuilder.BuildLinkArguments(new LinkRequest
        {
            ObjectFiles = ["/obj/a.o"],
            OutputFile = "/lib/libGame.so",
            OutputType = TargetType.SharedLibrary,
            Configuration = configuration
        });

        arguments.Should().Contain("-Wl,-z,max-page-size=16384").And.Contain("-Wl,--gc-sections");
    }

    [Theory]
    [InlineData(BuildConfiguration.Debug, true)]
    [InlineData(BuildConfiguration.Development, true)]
    [InlineData(BuildConfiguration.Shipping, false)]
    public void CompileArguments_KeepFramePointersInDebugAndProfiledBuilds(BuildConfiguration configuration, bool keepsFramePointers)
    {
        var arguments = CreateToolchain(TargetArchitecture.ARM64).CommandBuilder.BuildCompileArguments(
            new CompileRequest
            {
                SourceFile = "/src/Main.cpp",
                OutputFile = "/obj/Main.o",
                Configuration = configuration
            },
            "/obj/Main.d");

        arguments.Should().Contain("-fPIC").And.Contain("-DANDROID");
        arguments.Contains("-fno-omit-frame-pointer").Should().Be(keepsFramePointers);
    }

    [Fact]
    public void Graph_CompilesAndLinksASharedLibraryWithNdkCommands()
    {
        var project = Path.Combine(_root, "Project");
        var source = Path.Combine(project, "Source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "Main.cpp"), "extern \"C\" int helper(void);\nint entry() { return helper(); }\n");
        File.WriteAllText(Path.Combine(source, "Helper.c"), "int helper(void) { return 0; }\n");
        var context = new BuildContext
        {
            Platform = TargetPlatform.Android,
            Architecture = TargetArchitecture.ARM64,
            Configuration = BuildConfiguration.Development,
            ProjectRoot = project,
            IntermediateDirectory = Path.Combine(project, "Intermediate"),
            OutputDirectory = Path.Combine(project, "Binaries"),
            ParallelJobs = 1
        };
        var toolchain = CreateToolchain(TargetArchitecture.ARM64);
        var module = new GameModule(context) { SourceDirectory = "Source" };
        var target = new GameTarget(context) { Type = TargetType.SharedLibrary };

        var graph = new ActionGraphBuilder(context, toolchain, new Sha256DigestCalculator()).Build(target, [module]);

        var compiles = graph.Actions.Where(action => action.Type == ActionType.Compile).ToList();
        compiles.Should().HaveCount(2);
        compiles.Should().OnlyContain(action => action.CommandLine.StartsWith($"\"{toolchain.CompilerPath}\" @\"", StringComparison.Ordinal));
        var helper = ReadResponseFile(compiles.Single(action => action.Description == "Compile Helper.c"));
        helper.Should().Contain("--target=aarch64-linux-android29").And.Contain("-x c").And.Contain("-fPIC")
            .And.Contain($"--sysroot=\"{toolchain.SysrootPath}\"");

        var link = graph.Actions.Single(action => action.Type == ActionType.Link);
        link.CommandLine.Should().StartWith($"\"{toolchain.LinkerPath}\" @\"");
        link.Outputs.Should().Contain(output => output.Path.EndsWith(".so", StringComparison.Ordinal));
        ReadResponseFile(link).Should().Contain("-shared").And.Contain("-Wl,-z,max-page-size=16384")
            .And.Contain("--target=aarch64-linux-android29");
    }

    private AndroidNdkToolchain CreateToolchain(TargetArchitecture architecture, int apiLevel = AndroidNdkToolchain.DefaultApiLevel) =>
        new(new SDKInfo { Version = NdkVersion, InstallPath = Ndk }, architecture, apiLevel);

    private static CompileRequest Compile(string source) => new()
    {
        SourceFile = source,
        OutputFile = Path.ChangeExtension(source.Replace("/src/", "/obj/", StringComparison.Ordinal), ".o"),
        Configuration = BuildConfiguration.Development
    };

    private static string ReadResponseFile(BuildAction action)
    {
        var match = ResponseFileRegex().Match(action.CommandLine);
        match.Success.Should().BeTrue($"'{action.CommandLine}' passes its arguments in a response file");
        return File.ReadAllText(match.Groups[1].Value);
    }

    [GeneratedRegex("@\"(.+)\"$")]
    private static partial Regex ResponseFileRegex();

    private sealed class GameModule(BuildContext context) : ModuleRules(context);
    private sealed class GameTarget(BuildContext context) : TargetRules(context);
}
