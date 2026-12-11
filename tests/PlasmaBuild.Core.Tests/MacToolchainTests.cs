// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Platforms.Apple;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// macOS builds: universal binaries, dSYM generation, libtool archives and application bundles. These run on any
/// host, so they check the generated commands, actions and files rather than running Apple's tools.
/// </summary>
public sealed class MacToolchainTests : IDisposable
{
    private static readonly CodeGenerationSettings Universal = new() { UniversalBinary = true };

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildMacToolchain-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static MacCommandBuilder CreateBuilder(string architecture = "arm64") => new()
    {
        TargetTriple = $"{architecture}-apple-macos13.3",
        ArchitectureName = architecture,
        DeploymentTarget = "13.3",
        DsymutilPath = "/usr/bin/dsymutil"
    };

    private static CompileRequest CreateCompile(CodeGenerationSettings settings, bool createPch = false, string? pch = null) => new()
    {
        SourceFile = createPch ? "/src/Pch.h" : "/src/Main.cpp",
        OutputFile = createPch ? "/obj/PCH/Pch.h.pch" : "/obj/Main.o",
        Configuration = BuildConfiguration.Development,
        CreatePrecompiledHeader = createPch,
        PrecompiledHeader = pch,
        PrecompiledHeaderInclude = createPch || pch != null ? "/src/Pch.h" : null,
        CodeGeneration = settings
    };

    private static LinkRequest CreateLink(CodeGenerationSettings settings, TargetType type = TargetType.Executable, bool debugInfo = true) => new()
    {
        ObjectFiles = ["/obj/Main.o"],
        OutputFile = "/bin/Game",
        OutputType = type,
        Configuration = BuildConfiguration.Development,
        GenerateDebugInfo = debugInfo,
        CodeGeneration = settings
    };

    [Fact]
    public void Compile_NotUniversal_KeepsTheTargetTriple()
    {
        var args = CreateBuilder().BuildCompileArguments(CreateCompile(CodeGenerationSettings.Default), "/obj/Main.o.d");

        args.Should().Contain("--target=arm64-apple-macos13.3");
        args.Should().NotContain(arg => arg.StartsWith("-arch", StringComparison.Ordinal));
    }

    [Fact]
    public void Compile_Universal_BuildsBothArchitectures()
    {
        var args = CreateBuilder().BuildCompileArguments(CreateCompile(Universal), "/obj/Main.o.d");

        args.Should().NotContain(arg => arg.StartsWith("--target", StringComparison.Ordinal));
        args.Take(3).Should().Equal("-arch arm64", "-arch x86_64", "-mmacosx-version-min=13.3");
    }

    [Fact]
    public void Compile_UniversalPrecompiledHeader_IsBuiltForTheTargetArchitectureOnly()
    {
        var args = CreateBuilder("x86_64").BuildCompileArguments(CreateCompile(Universal, createPch: true), "/obj/PCH/Pch.h.pch.d");

        args.Where(arg => arg.StartsWith("-arch", StringComparison.Ordinal)).Should().Equal("-arch x86_64");
        args.Should().Contain("-mmacosx-version-min=13.3");
    }

    [Fact]
    public void Compile_UniversalPchConsumer_UsesThePchForOneArchitectureAndTheHeaderForTheOther()
    {
        var args = CreateBuilder().BuildCompileArguments(CreateCompile(Universal, pch: "/obj/PCH/Pch.h.pch"), "/obj/Main.o.d");

        var probe = Path.ChangeExtension("/obj/PCH/Pch.h.pch", null);
        args.Should().Contain($"-Xarch_arm64 -include\"{probe}\" -Xarch_x86_64 -include\"/src/Pch.h\"");
        args.Should().NotContain(arg => arg.StartsWith("-include-pch", StringComparison.Ordinal));
    }

    [Fact]
    public void Compile_PchConsumerNotUniversal_IncludesThePch()
    {
        var args = CreateBuilder().BuildCompileArguments(CreateCompile(CodeGenerationSettings.Default, pch: "/obj/PCH/Pch.h.pch"), "/obj/Main.o.d");

        args.Should().Contain("-include-pch \"/obj/PCH/Pch.h.pch\"");
    }

    [Fact]
    public void PrecompiledHeaderFileName_KeepsTheHeaderNameSoClangCanFindIt()
    {
        CreateBuilder().GetPrecompiledHeaderFileName("/src/Pch.h").Should().Be("Pch.h.pch");
    }

    [Fact]
    public void Link_Universal_BuildsBothArchitectures()
    {
        var args = CreateBuilder().BuildLinkArguments(CreateLink(Universal));

        args.Should().NotContain(arg => arg.StartsWith("--target", StringComparison.Ordinal));
        args.Take(3).Should().Equal("-arch arm64", "-arch x86_64", "-mmacosx-version-min=13.3");
    }

    [Theory]
    [InlineData(TargetType.Executable, true, true)]
    [InlineData(TargetType.Executable, false, false)]
    [InlineData(TargetType.SharedLibrary, true, false)]
    public void Link_AppBundleExecutable_FindsLibrariesInTheBundlesFrameworks(TargetType type, bool appBundle, bool expected)
    {
        var args = CreateBuilder().BuildLinkArguments(CreateLink(new CodeGenerationSettings { AppBundle = appBundle }, type));

        args.Contains("-Wl,-rpath,@executable_path/../Frameworks").Should().Be(expected);
        args.Should().Contain("-Wl,-rpath,@loader_path");
    }

    [Fact]
    public void Archive_UsesLibtool()
    {
        var args = CreateBuilder().BuildArchiveArguments(new ArchiveRequest { ObjectFiles = ["/obj/a.o", "/obj/b.o"], OutputFile = "/lib/Core.a" });

        args.Should().Equal("-static", "-no_warning_for_no_symbols", "-o \"/lib/Core.a\"", "\"/obj/a.o\"", "\"/obj/b.o\"");
    }

    [Fact]
    public void PostLink_WithDebugInfo_GeneratesADsym()
    {
        var command = CreateBuilder().GetPostLinkCommands(CreateLink(CodeGenerationSettings.Default)).Should().ContainSingle().Subject;

        command.ToolPath.Should().Be("/usr/bin/dsymutil");
        command.Arguments.Should().Equal("\"/bin/Game\"", "-o \"/bin/Game.dSYM\"");
        command.Outputs.Should().Equal(Path.Combine("/bin/Game.dSYM", "Contents", "Resources", "DWARF", "Game"));
    }

    [Fact]
    public void PostLink_WithoutDebugInfo_DoesNothing()
    {
        CreateBuilder().GetPostLinkCommands(CreateLink(CodeGenerationSettings.Default, debugInfo: false)).Should().BeEmpty();
    }

    [Fact]
    public void MacToolchain_UsesTheDetectedLibtoolAndDsymutil()
    {
        var sdk = new SDKInfo
        {
            Version = "15.0",
            InstallPath = "/xcode/bin",
            AdditionalPaths = new Dictionary<string, string>
            {
                ["ClangPath"] = "/xcode/bin/clang++",
                ["LibtoolPath"] = "/xcode/bin/libtool",
                ["DsymutilPath"] = "/xcode/bin/dsymutil",
                ["DeploymentTarget"] = "14.0"
            }
        };

        var toolchain = new MacToolchain(sdk, TargetArchitecture.X64);

        toolchain.ArchiverPath.Should().Be("/xcode/bin/libtool");
        var builder = toolchain.CommandBuilder.Should().BeOfType<MacCommandBuilder>().Subject;
        builder.DsymutilPath.Should().Be("/xcode/bin/dsymutil");
        builder.ArchitectureName.Should().Be("x86_64");
        builder.DeploymentTarget.Should().Be("14.0");
        builder.TargetTriple.Should().Be("x86_64-apple-macos14.0");
    }

    [Fact]
    public void CodeGenerationSettings_TakeTheMacSettings_AndBundleOnlyExecutables()
    {
        var context = CreateContext(TargetPlatform.Mac);
        var executable = new GraphTarget(context);
        executable.MacSettings.UniversalBinary = true;
        executable.MacSettings.AppBundle = true;
        var library = new GraphTarget(context) { Type = TargetType.SharedLibrary };
        library.MacSettings.AppBundle = true;

        executable.GetCodeGenerationSettings().Should().Match<CodeGenerationSettings>(settings => settings.UniversalBinary && settings.AppBundle);
        library.GetCodeGenerationSettings().AppBundle.Should().BeFalse();
    }

    [Fact]
    public void InfoPlist_HasTheBundleKeys_AndTakesTypedEntries()
    {
        var settings = new MacTargetSettings { BundleIdentifier = "com.example.game", BundleVersion = "2.1" };
        settings.InfoPlistEntries["LSApplicationCategoryType"] = "public.app-category.games";
        settings.InfoPlistEntries["NSHighResolutionCapable"] = false;
        settings.InfoPlistEntries["LSMinimumSystemVersionByArchitecture"] = 3;
        settings.InfoPlistEntries["NSHumanReadableCopyright"] = "A & B";

        var plist = MacAppBundle.CreateInfoPlist("Game", settings);

        plist.Should().StartWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        plist.Should().Contain("<key>CFBundleExecutable</key>\n\t<string>Game</string>");
        plist.Should().Contain("<key>CFBundleIdentifier</key>\n\t<string>com.example.game</string>");
        plist.Should().Contain("<key>CFBundlePackageType</key>\n\t<string>APPL</string>");
        plist.Should().Contain("<key>CFBundleShortVersionString</key>\n\t<string>2.1</string>");
        plist.Should().Contain("<key>NSHighResolutionCapable</key>\n\t<false/>");
        plist.Should().Contain("<key>LSMinimumSystemVersionByArchitecture</key>\n\t<integer>3</integer>");
        plist.Should().Contain("<string>A &amp; B</string>");
        plist.Should().Contain("<string>public.app-category.games</string>");
    }

    [Fact]
    public void InfoPlist_DefaultIdentifier_IsDerivedFromTheExecutable()
    {
        MacAppBundle.CreateInfoPlist("My Game", new MacTargetSettings())
            .Should().Contain("<string>com.example.My-Game</string>");
    }

    [Fact]
    public async Task Graph_MacExecutable_GetsADsymAndAnAppBundle()
    {
        var context = CreateContext(TargetPlatform.Mac);
        var output = Path.Combine(_root, "Binaries");
        var library = Path.Combine(output, "Engine.dylib");
        var plugin = Path.Combine(output, "Plugin.dylib");
        var content = Path.Combine(_root, "Content");
        Directory.CreateDirectory(Path.Combine(content, "Maps"));
        File.WriteAllText(Path.Combine(content, "Maps", "Start.map"), "map");
        var target = new GraphTarget(context) { OutputName = "Game" };
        target.MacSettings.AppBundle = true;
        target.MacSettings.BundleIdentifier = "com.example.game";
        target.MacSettings.BundleResources.Add("Content");
        target.MacSettings.BundleFrameworks.Add("Binaries/Plugin.dylib");

        var graph = BuildGraph(context, target, [library]);

        var link = graph.Actions.Single(action => action.Type == ActionType.Link);
        var executable = link.Outputs.Single().Path;
        ReadArguments(link).Should().Contain("-Wl,-rpath,@executable_path/../Frameworks");

        var dsym = graph.Actions.Single(action => action.Description == "Generate Game.dSYM");
        dsym.CommandLine.Should().Be($"\"/usr/bin/dsymutil\" \"{executable}\" -o \"{executable}.dSYM\"");
        dsym.Outputs.Single().Path.Should().Be(Path.Combine(executable + ".dSYM", "Contents", "Resources", "DWARF", "Game"));
        dsym.Dependencies.Should().Equal(link);

        var bundle = graph.Actions.Single(action => action.Description == "Bundle Game.app");
        bundle.Dependencies.Should().Equal(link);
        var contents = Path.Combine(executable + ".app", "Contents");
        bundle.Outputs.Select(file => file.Path).Should().BeEquivalentTo(
            Path.Combine(contents, "Info.plist"),
            Path.Combine(contents, "MacOS", "Game"),
            Path.Combine(contents, "Frameworks", "Engine.dylib"),
            Path.Combine(contents, "Frameworks", "Plugin.dylib"),
            Path.Combine(contents, "Resources", "Content", "Maps", "Start.map"));
        bundle.Inputs.Select(file => file.Path).Should().Contain([executable, library, plugin]);

        File.WriteAllText(executable, "executable");
        File.WriteAllText(library, "library");
        File.WriteAllText(plugin, "plugin");
        var result = await bundle.ManagedAction!(new BuildStepContext { WorkingDirectory = _root, Environment = new Dictionary<string, string>() }, CancellationToken.None);

        result.Success.Should().BeTrue(result.StandardError);
        File.ReadAllText(Path.Combine(contents, "MacOS", "Game")).Should().Be("executable");
        File.ReadAllText(Path.Combine(contents, "Frameworks", "Plugin.dylib")).Should().Be("plugin");
        File.ReadAllText(Path.Combine(contents, "Resources", "Content", "Maps", "Start.map")).Should().Be("map");
        File.ReadAllText(Path.Combine(contents, "Info.plist")).Should().Contain("<string>com.example.game</string>");
        bundle.Outputs.Should().OnlyContain(file => File.GetLastWriteTimeUtc(file.Path) >= File.GetLastWriteTimeUtc(executable));
    }

    [Fact]
    public async Task AppBundle_MissingFile_FailsWithItsPath()
    {
        var bundle = MacAppBundle.Create(Path.Combine(_root, "Game"), new MacTargetSettings(), [], _root);

        var result = bundle.Write();

        result.Success.Should().BeFalse();
        result.StandardError.Should().Contain(Path.Combine(_root, "Game"));
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Graph_NoDebugInfoOrNotMac_HasNoBundleOrDsym(bool mac, bool debugInfo)
    {
        var platform = mac ? TargetPlatform.Mac : TargetPlatform.Linux;
        var context = CreateContext(platform);
        var target = new GraphTarget(context) { OutputName = "Game", GenerateDebugInfo = debugInfo };
        target.MacSettings.AppBundle = platform != TargetPlatform.Mac;

        var graph = BuildGraph(context, target, []);

        // Bundles are macOS only, whatever the target asks for; dsymutil runs only when there is debug information.
        graph.Actions.Should().NotContain(action => action.Type == ActionType.Copy);
        graph.Actions.Any(action => action.Type == ActionType.Custom).Should().Be(debugInfo);
    }

    private BuildContext CreateContext(TargetPlatform platform) => new()
    {
        Platform = platform,
        Architecture = TargetArchitecture.ARM64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        OutputDirectory = Path.Combine(_root, "Binaries"),
        IntermediateDirectory = Path.Combine(_root, "Intermediate")
    };

    private ActionGraph BuildGraph(BuildContext context, TargetRules target, IReadOnlyList<string> importLibraries)
    {
        var source = Path.Combine(_root, "Source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "Main.cpp"), "int main() { return 0; }\n");
        var module = new GraphModule(context) { SourceDirectory = "Source" };
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(CreateBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("clang++");
        toolchain.SetupGet(value => value.LinkerPath).Returns("clang++");
        toolchain.SetupGet(value => value.ArchiverPath).Returns("libtool");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".o");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns("");
        toolchain.SetupGet(value => value.SharedLibraryExtension).Returns(".dylib");
        toolchain.SetupGet(value => value.StaticLibraryExtension).Returns(".a");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());

        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator())
            .Build(target, [module], [module], importLibraries);
    }

    private static string ReadArguments(BuildAction action) =>
        File.ReadAllText(action.Inputs.Single(input => input.Path.EndsWith(".rsp", StringComparison.Ordinal)).Path);

    private sealed class GraphModule(BuildContext context) : ModuleRules(context);
    private sealed class GraphTarget(BuildContext context) : TargetRules(context);
}
