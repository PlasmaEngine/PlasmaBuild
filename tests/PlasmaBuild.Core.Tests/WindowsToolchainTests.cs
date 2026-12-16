// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Runtime.InteropServices;
using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Platforms.Windows;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Windows builds with MSVC and clang-cl: host tools, subsystem, C runtime and resource scripts.
/// </summary>
public sealed class WindowsToolchainTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildWindowsToolchain-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private BuildContext CreateContext(BuildConfiguration configuration = BuildConfiguration.Development) => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = configuration,
        ProjectRoot = _root,
        OutputDirectory = Path.Combine(_root, "Binaries"),
        IntermediateDirectory = Path.Combine(_root, "Intermediate")
    };

    private static CompileRequest CreateCompile(BuildConfiguration configuration, CodeGenerationSettings settings) => new()
    {
        SourceFile = @"C:\src\Main.cpp",
        OutputFile = @"C:\obj\Main.obj",
        Configuration = configuration,
        CodeGeneration = settings
    };

    private static LinkRequest CreateLink(TargetType type, CodeGenerationSettings settings) => new()
    {
        ObjectFiles = [@"C:\obj\Main.obj"],
        OutputFile = @"C:\bin\Game.exe",
        OutputType = type,
        Configuration = BuildConfiguration.Development,
        CodeGeneration = settings
    };

    [Theory]
    [InlineData(BuildConfiguration.Debug, false, "/MDd")]
    [InlineData(BuildConfiguration.Development, false, "/MD")]
    [InlineData(BuildConfiguration.Debug, true, "/MTd")]
    [InlineData(BuildConfiguration.Shipping, true, "/MT")]
    public void Compile_RuntimeLibrary_FollowsTheConfigurationAndStaticRuntimeSetting(
        BuildConfiguration configuration, bool staticRuntime, string expected)
    {
        var args = new MsvcCommandBuilder().BuildCompileArguments(
            CreateCompile(configuration, new CodeGenerationSettings { StaticRuntimeLibrary = staticRuntime }), @"C:\obj\Main.obj.deps.json");

        args.Where(arg => arg is "/MD" or "/MDd" or "/MT" or "/MTd").Should().Equal(expected);
    }

    [Theory]
    [InlineData(TargetType.Executable, WindowsSubsystem.Auto, null)]
    [InlineData(TargetType.Executable, WindowsSubsystem.Console, "/SUBSYSTEM:CONSOLE")]
    [InlineData(TargetType.Executable, WindowsSubsystem.Windows, "/SUBSYSTEM:WINDOWS")]
    [InlineData(TargetType.SharedLibrary, WindowsSubsystem.Windows, null)]
    public void Link_Subsystem_IsSetOnlyForExecutablesThatChooseOne(TargetType type, WindowsSubsystem subsystem, string? expected)
    {
        var args = new MsvcCommandBuilder().BuildLinkArguments(CreateLink(type, new CodeGenerationSettings { WindowsSubsystem = subsystem }));

        var flags = args.Where(arg => arg.StartsWith("/SUBSYSTEM", StringComparison.Ordinal));
        if (expected == null) flags.Should().BeEmpty();
        else flags.Should().Equal(expected);
    }

    [Fact]
    public void CodeGenerationSettings_TakeTheWindowsSettings()
    {
        var target = new SettingsTarget(CreateContext());
        target.WindowsSettings.Subsystem = WindowsSubsystem.Console;
        target.WindowsSettings.StaticRuntimeLibrary = true;

        var settings = target.GetCodeGenerationSettings();

        settings.WindowsSubsystem.Should().Be(WindowsSubsystem.Console);
        settings.StaticRuntimeLibrary.Should().BeTrue();
    }

    [Theory]
    [InlineData(Architecture.Arm64, true, "arm64")]
    [InlineData(Architecture.Arm64, false, "x64")]
    [InlineData(Architecture.X64, true, "x64")]
    [InlineData(Architecture.X86, false, "x86")]
    public void HostArchitecture_ArmWindowsUsesNativeToolsWhenInstalled(Architecture os, bool armToolsInstalled, string expected)
    {
        MsvcToolchain.GetHostArchitecture(os, host => host == "arm64" && armToolsInstalled).Should().Be(expected);
    }

    [Fact]
    public void MsvcToolchain_RunsTheToolsBuiltForThisMachine()
    {
        var vcTools = Path.Combine(_root, "VC");
        foreach (var host in new[] { "x64", "arm64" })
        {
            var bin = Path.Combine(vcTools, "bin", $"Host{host}", "arm64");
            Directory.CreateDirectory(bin);
            File.WriteAllText(Path.Combine(bin, "cl.exe"), "");
        }

        var toolchain = new MsvcToolchain(
            new SDKInfo { Version = "14", InstallPath = _root, AdditionalPaths = new Dictionary<string, string> { ["VCToolsInstallDir"] = vcTools } },
            TargetArchitecture.ARM64);

        var expectedHost = RuntimeInformation.OSArchitecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => "x64"
        };
        toolchain.CompilerPath.Should().Be(Path.Combine(vcTools, "bin", $"Host{expectedHost}", "arm64", "cl.exe"));
        toolchain.LinkerPath.Should().Be(Path.Combine(vcTools, "bin", $"Host{expectedHost}", "arm64", "link.exe"));
    }

    // These fixtures model a filesystem through Path.Combine on the test host.
    private static string HostPath(string path) => path.Replace('\\', Path.DirectorySeparatorChar);

    [Theory]
    [InlineData("arm64", new[] { @"bin\10.0.1\arm64\rc.exe", @"bin\10.0.1\x64\rc.exe" }, @"bin\10.0.1\arm64\rc.exe")]
    [InlineData("arm64", new[] { @"bin\10.0.1\x64\rc.exe" }, @"bin\10.0.1\x64\rc.exe")]
    [InlineData("x64", new[] { @"bin\x64\rc.exe" }, @"bin\x64\rc.exe")]
    [InlineData("x64", new string[0], null)]
    public void FindResourceCompiler_PrefersTheHostsOwnRc(string host, string[] installed, string? expected)
    {
        var sdk = @"C:\Kits\10";
        var files = installed.Select(file => Path.Combine(sdk, HostPath(file))).ToHashSet(StringComparer.OrdinalIgnoreCase);

        MsvcToolchain.FindResourceCompiler(sdk, "10.0.1", host, files.Contains)
            .Should().Be(expected == null ? null : Path.Combine(sdk, HostPath(expected)));
        MsvcToolchain.FindResourceCompiler("", "10.0.1", host, _ => true).Should().BeNull();
    }

    [Fact]
    public void MsvcToolchain_FindsRcInTheWindowsSdk()
    {
        var sdk = Path.Combine(_root, "Kits");
        var rc = Path.Combine(sdk, "bin", "10.0.1", "x64", "rc.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(rc)!);
        File.WriteAllText(rc, "");
        var paths = new Dictionary<string, string> { ["WindowsSdkDir"] = sdk, ["WindowsSdkVersion"] = "10.0.1" };

        var toolchain = new MsvcToolchain(new SDKInfo { Version = "14", InstallPath = _root, AdditionalPaths = paths }, TargetArchitecture.X64);

        toolchain.As<IToolchain>().ResourceCompilerPath.Should().Be(rc);
    }

    [Fact]
    public void Graph_ResourceScripts_AreCompiledFromTheirFolderAndLinked()
    {
        var context = CreateContext(BuildConfiguration.Debug);
        var source = WriteModuleSources(("Main.cpp", "int main() { return 0; }"), ("App.rc", "1 ICON \"App.ico\""),
            (Path.Combine("Platforms", "Linux", "Linux.rc"), ""));
        var target = new SettingsTarget(context) { OutputName = "Game" };
        target.GlobalDefinitions.Add("GAME_BUILD=1");
        var module = new GraphModule(context) { SourceDirectory = "Source" };
        module.PublicDefinitions.Add("GAME_NAME=\\\"Demo\\\"");

        var graph = BuildGraph(context, target, module, @"C:\Kits\bin\rc.exe");

        var resource = graph.Actions.Should().ContainSingle(action => action.Description.StartsWith("Compile ", StringComparison.Ordinal) && action.Description.EndsWith(".rc", StringComparison.Ordinal)).Subject;
        var script = Path.Combine(source, "App.rc");
        var res = resource.Outputs.Single().Path;
        Path.GetFileName(res).Should().Be("App.rc.res");
        resource.Type.Should().Be(ActionType.Custom);
        resource.CommandLine.Should().Be($"\"C:\\Kits\\bin\\rc.exe\" /nologo /fo \"{res}\" /d_DEBUG /dGAME_BUILD=1 /dGAME_NAME=\\\"Demo\\\" \"{script}\"");
        resource.WorkingDirectory.Should().Be(source);
        resource.Environment["INCLUDE"].Should().StartWith(source).And.EndWith(@";C:\Kits\Include\um");

        var link = graph.Actions.Single(action => action.Type == ActionType.Link);
        link.Dependencies.Should().Contain(resource);
        File.ReadAllText(link.Inputs.Single(input => input.Path.EndsWith(".rsp", StringComparison.Ordinal)).Path)
            .Should().Contain($"\"{res}\"");
    }

    [Theory]
    [InlineData(TargetType.StaticLibrary, @"C:\Kits\bin\rc.exe")]
    [InlineData(TargetType.Executable, null)]
    public void Graph_ResourceScripts_AreSkippedForStaticLibrariesAndToolchainsWithoutRc(TargetType type, string? resourceCompiler)
    {
        var context = CreateContext();
        WriteModuleSources(("Main.cpp", "int main() { return 0; }"), ("App.rc", ""));
        var target = new SettingsTarget(context) { OutputName = "Game", Type = type };

        var graph = BuildGraph(context, target, new GraphModule(context) { SourceDirectory = "Source" }, resourceCompiler);

        graph.Actions.Should().NotContain(action => action.Description == "Compile App.rc");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("msvc", false)]
    [InlineData("MSVC", false)]
    [InlineData("clang-cl", true)]
    [InlineData(@"C:\LLVM\bin\clang-cl.exe", true)]
    public void ClangCl_IsRequestedThroughTheEnvironmentVariable(string? value, bool expected)
    {
        ClangClToolchain.IsRequested(value == null ? null : HostPath(value)).Should().Be(expected);
    }

    [Fact]
    public void ClangCl_UnknownCompilerValue_IsRejected()
    {
        var act = () => ClangClToolchain.IsRequested("gcc");

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{ClangClToolchain.CompilerVariable}*'gcc'*clang-cl*");
    }

    [Theory]
    [InlineData("clang-cl", "arm64", @"C:\VS\VC\Tools\Llvm\ARM64\bin")]
    [InlineData("clang-cl", "x64", @"C:\VS\VC\Tools\Llvm\x64\bin")]
    [InlineData(@"D:\Tools\LLVM\clang-cl.exe", "x64", @"D:\Tools\LLVM")]
    public void ClangCl_FindTools_UsesTheRequestedOrVisualStudioLlvm(string requested, string host, string expectedFolder)
    {
        string[] folders = [HostPath(@"C:\VS\VC\Tools\Llvm\ARM64\bin"), HostPath(@"C:\VS\VC\Tools\Llvm\x64\bin"), HostPath(@"C:\Program Files\LLVM\bin"), HostPath(@"D:\Tools\LLVM")];
        var installed = folders
            .SelectMany(folder => new[] { "clang-cl.exe", "lld-link.exe", "llvm-lib.exe" }.Select(tool => Path.Combine(folder, tool)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var tools = ClangClToolchain.FindTools(HostPath(requested), [HostPath(@"C:\Old"), HostPath(@"C:\VS")], HostPath(@"C:\Program Files"), host, installed.Contains, _ => null);

        tools.Should().Be(new LlvmWindowsTools(
            Path.Combine(HostPath(expectedFolder), "clang-cl.exe"), Path.Combine(HostPath(expectedFolder), "lld-link.exe"), Path.Combine(HostPath(expectedFolder), "llvm-lib.exe")));
    }

    [Fact]
    public void ClangCl_FindTools_NeedsAllThreeToolsInOneFolder()
    {
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            HostPath(@"C:\Program Files\LLVM\bin\clang-cl.exe"),
            HostPath(@"C:\Program Files\LLVM\bin\lld-link.exe"),
            HostPath(@"C:\Tools\clang-cl.exe"), HostPath(@"C:\Tools\lld-link.exe"), HostPath(@"C:\Tools\llvm-lib.exe")
        };

        ClangClToolchain.FindTools("clang-cl", [HostPath(@"C:\VS")], HostPath(@"C:\Program Files"), "x64", installed.Contains, _ => HostPath(@"C:\Tools\clang-cl.exe"))
            .Should().Be(new LlvmWindowsTools(HostPath(@"C:\Tools\clang-cl.exe"), HostPath(@"C:\Tools\lld-link.exe"), HostPath(@"C:\Tools\llvm-lib.exe")));
        ClangClToolchain.FindTools("clang-cl", [HostPath(@"C:\VS")], HostPath(@"C:\Program Files"), "x64", installed.Contains, _ => null).Should().BeNull();
    }

    [Fact]
    public void ClangCl_Toolchain_RunsTheLlvmToolsWithTheMsvcEnvironment()
    {
        var sdk = new SDKInfo { Version = "14", InstallPath = _root, AdditionalPaths = new Dictionary<string, string> { ["VCToolsInstallDir"] = @"C:\VC" } };

        var toolchain = new ClangClToolchain(sdk, TargetArchitecture.ARM64, new LlvmWindowsTools(@"C:\LLVM\clang-cl.exe", @"C:\LLVM\lld-link.exe", @"C:\LLVM\llvm-lib.exe"));

        toolchain.Name.Should().Be("clang-cl");
        toolchain.CompilerPath.Should().Be(@"C:\LLVM\clang-cl.exe");
        toolchain.LinkerPath.Should().Be(@"C:\LLVM\lld-link.exe");
        toolchain.ArchiverPath.Should().Be(@"C:\LLVM\llvm-lib.exe");
        toolchain.CommandBuilder.Should().BeOfType<ClangClCommandBuilder>().Which.Architecture.Should().Be(TargetArchitecture.ARM64);
        toolchain.Environment.Should().ContainKeys("INCLUDE", "LIB");
    }

    [Fact]
    public void ClangCl_Compile_WritesMakeDependenciesAndNamesTheTarget()
    {
        var builder = new ClangClCommandBuilder { Architecture = TargetArchitecture.ARM64 };

        var args = builder.BuildCompileArguments(
            CreateCompile(BuildConfiguration.Development, new CodeGenerationSettings { LinkTimeOptimization = true }), @"C:\obj\Main.obj.d");

        builder.DependencyFormat.Should().Be(CompilerDependencyFormat.Make);
        builder.GetDependencyFilePath(@"C:\obj\Main.obj").Should().Be(@"C:\obj\Main.obj.d");
        args.Should().ContainInOrder("/clang:-MMD", "/clang:-MF\"C:\\obj\\Main.obj.d\"", "/clang:-MT\"C:\\obj\\Main.obj\"");
        args.Should().NotContain(arg => arg.StartsWith("/sourceDependencies", StringComparison.Ordinal));
        args[1].Should().Be("--target=aarch64-pc-windows-msvc");
        args.Should().Contain("-flto=thin").And.NotContain("/GL");
        args.Should().Contain("/MD");
    }

    [Fact]
    public void ClangCl_LinkAndArchive_UseLldWithoutIncrementalOrLtcg()
    {
        var builder = new ClangClCommandBuilder { Architecture = TargetArchitecture.X64 };
        var settings = new CodeGenerationSettings { LinkTimeOptimization = true, WindowsSubsystem = WindowsSubsystem.Windows };

        var link = builder.BuildLinkArguments(CreateLink(TargetType.Executable, settings));
        var archive = builder.BuildArchiveArguments(new ArchiveRequest { ObjectFiles = [@"C:\obj\Main.obj"], OutputFile = @"C:\lib\Core.lib", CodeGeneration = settings });

        link.Should().Contain("/INCREMENTAL:NO").And.Contain("/SUBSYSTEM:WINDOWS").And.Contain("/MACHINE:X64");
        link.Should().NotContain("/LTCG");
        archive.Should().NotContain("/LTCG");
    }

    [Fact]
    public void ClangCl_ReportsSanitizersProfileGuidedOptimizationAndCoverageAsUnsupported()
    {
        var builder = new ClangClCommandBuilder();

        builder.GetUnsupportedSettings(new CodeGenerationSettings
        {
            Sanitizers = Sanitizers.Address,
            ProfileGuidedOptimization = ProfileGuidedOptimization.Generate,
            Coverage = true
        }).Should().HaveCount(3);
        builder.GetUnsupportedSettings(new CodeGenerationSettings { LinkTimeOptimization = true }).Should().BeEmpty();
    }

    private string WriteModuleSources(params (string Path, string Content)[] files)
    {
        var source = Path.Combine(_root, "Source");
        foreach (var (path, content) in files)
        {
            var file = Path.Combine(source, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }

        return source;
    }

    private static ActionGraph BuildGraph(BuildContext context, TargetRules target, ModuleRules module, string? resourceCompiler)
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new MsvcCommandBuilder { Architecture = TargetArchitecture.X64 });
        toolchain.SetupGet(value => value.CompilerPath).Returns("cl.exe");
        toolchain.SetupGet(value => value.LinkerPath).Returns("link.exe");
        toolchain.SetupGet(value => value.ArchiverPath).Returns("lib.exe");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.SharedLibraryExtension).Returns(".dll");
        toolchain.SetupGet(value => value.StaticLibraryExtension).Returns(".lib");
        toolchain.SetupGet(value => value.ResourceCompilerPath).Returns(resourceCompiler);
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string> { ["INCLUDE"] = @"C:\Kits\Include\um" });

        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(target, [module]);
    }

    private sealed class SettingsTarget(BuildContext context) : TargetRules(context);
    private sealed class GraphModule(BuildContext context) : ModuleRules(context);
}
