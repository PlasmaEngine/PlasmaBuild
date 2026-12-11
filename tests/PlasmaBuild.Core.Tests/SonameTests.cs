// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Platforms.Android;
using PlasmaBuild.Platforms.Unix;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// ELF shared libraries record their file name as their SONAME.
/// </summary>
public sealed class SonameTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildSonameTests-{Guid.NewGuid():N}");

    [Fact]
    public void BuildLinkArguments_SharedLibrary_WritesSonameAfterShared()
    {
        var arguments = new UnixCommandBuilder { WriteSoname = true }
            .BuildLinkArguments(CreateRequest("/out/libCore.so", TargetType.SharedLibrary)).ToList();

        arguments.Should().Contain("-Wl,-soname,libCore.so");
        arguments.IndexOf("-Wl,-soname,libCore.so").Should().Be(arguments.IndexOf("-shared") + 1);
    }

    [Fact]
    public void BuildLinkArguments_FileNameWithSpace_QuotesSoname()
    {
        var arguments = new ClangCommandBuilder { WriteSoname = true }
            .BuildLinkArguments(CreateRequest("/out dir/lib My Core.so", TargetType.SharedLibrary));

        arguments.Should().Contain("\"-Wl,-soname,lib My Core.so\"");
    }

    [Theory]
    [InlineData(TargetType.Executable)]
    [InlineData(TargetType.StaticLibrary)]
    public void BuildLinkArguments_OtherOutputs_HaveNoSoname(TargetType type)
    {
        var arguments = new UnixCommandBuilder { WriteSoname = true }.BuildLinkArguments(CreateRequest("/out/App", type));

        arguments.Should().NotContain(argument => argument.Contains("-soname"));
    }

    [Fact]
    public void BuildLinkArguments_RequestOptOut_HasNoSoname()
    {
        var request = CreateRequest("/out/libCore.so", TargetType.SharedLibrary, writeSoname: false);

        new UnixCommandBuilder { WriteSoname = true }.BuildLinkArguments(request)
            .Should().NotContain(argument => argument.Contains("-soname"));
    }

    [Fact]
    public void BuildLinkArguments_BuilderWithoutSoname_HasNoSoname()
    {
        // Apple's ld64 records an install name instead and rejects -soname.
        new ClangCommandBuilder().BuildLinkArguments(CreateRequest("/out/libCore.dylib", TargetType.SharedLibrary))
            .Should().NotContain(argument => argument.Contains("-soname"));
    }

    [Fact]
    public void ElfToolchains_WriteSoname()
    {
        var sdk = new SDKInfo { Version = "1.0", InstallPath = _root };

        new ClangToolchain(sdk, TargetPlatform.Linux, TargetArchitecture.X64).CommandBuilder
            .Should().BeOfType<UnixCommandBuilder>().Which.WriteSoname.Should().BeTrue();
        new AndroidNdkToolchain(sdk, TargetArchitecture.ARM64).CommandBuilder
            .Should().BeOfType<ClangCommandBuilder>().Which.WriteSoname.Should().BeTrue();
        new TestTarget(CreateContext()).WriteSoname.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Build_SharedLibraryTarget_FollowsTargetWriteSoname(bool writeSoname)
    {
        var context = CreateContext();
        var target = new TestTarget(context)
        {
            Type = TargetType.SharedLibrary,
            OutputName = "libCore",
            UseUnityBuild = false,
            WriteSoname = writeSoname
        };

        var graph = Build(context, target, CreateModule(context));

        var link = graph.Actions.Single(action => action.Type == ActionType.Link);
        var arguments = File.ReadAllText(link.Inputs.Single(input => input.Path.EndsWith(".link.rsp")).Path);
        if (writeSoname)
            arguments.Should().Contain("-Wl,-soname,libCore.so");
        else
            arguments.Should().NotContain("-soname");
    }

    private static LinkRequest CreateRequest(string output, TargetType type, bool writeSoname = true) => new()
    {
        ObjectFiles = ["/obj/a.o"],
        OutputFile = output,
        OutputType = type,
        Configuration = BuildConfiguration.Development,
        WriteSoname = writeSoname
    };

    private BuildContext CreateContext() => new()
    {
        Platform = TargetPlatform.Linux,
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
        File.WriteAllText(Path.Combine(source, "Core.cpp"), "int core() { return 0; }\n");
        return new TestModule(context) { SourceDirectory = "Source", PCHUsage = PCHUsage.NoPCHs, UseUnityBuild = false };
    }

    private static ActionGraph Build(BuildContext context, TargetRules target, ModuleRules module)
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new UnixCommandBuilder { WriteSoname = true });
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-compiler");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-linker");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".o");
        toolchain.SetupGet(value => value.SharedLibraryExtension).Returns(".so");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns("");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(target, [module]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);

    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
