// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms;
using PlasmaBuild.Platforms.WebAssembly;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// The WebAssembly platform model: descriptor, targets it cannot build, and the target settings.
/// </summary>
[Collection(PlatformRegistryCollection.Name)]
public sealed class WebAssemblyPlatformTests : IDisposable
{
    public WebAssemblyPlatformTests()
    {
        PlatformRegistry.ResetForTesting();
    }

    public void Dispose()
    {
        PlatformRegistry.ResetForTesting();
    }

    [Fact]
    public void Descriptor_IsAMonolithicWasm32Platform()
    {
        TargetPlatform.BuiltIn.Should().Contain(TargetPlatform.WebAssembly);
        var descriptor = PlatformRegistry.Get(TargetPlatform.WebAssembly)!;

        descriptor.DefaultArchitecture.Should().Be(TargetArchitecture.Wasm32);
        descriptor.SupportedArchitectures.Should().Equal(TargetArchitecture.Wasm32);
        descriptor.DefaultLinkType.Should().Be(LinkType.Monolithic);
        descriptor.SupportsSharedLibraries.Should().BeFalse();
        descriptor.Groups.Should().Contain("WebAssembly");
    }

    [Fact]
    public void Platform_ParsesByName()
    {
        PlatformRegistry.TryGet("webassembly", out var descriptor).Should().BeTrue();
        descriptor.Platform.Should().Be(TargetPlatform.WebAssembly);
    }

    [Fact]
    public void SharedLibraryTarget_IsUnsupported()
    {
        var target = CreateTarget(TargetType.SharedLibrary);

        PlatformTargetSupport.GetUnsupportedReason(TargetPlatform.WebAssembly, target)
            .Should().Contain("shared library");
    }

    [Fact]
    public void ModularLink_IsUnsupported()
    {
        var target = CreateTarget(TargetType.Executable);
        target.LinkType = LinkType.Modular;

        PlatformTargetSupport.GetUnsupportedReason(TargetPlatform.WebAssembly, target)
            .Should().Contain("modular link");
    }

    [Theory]
    [InlineData(TargetType.Executable)]
    [InlineData(TargetType.StaticLibrary)]
    public void ProgramsAndStaticLibraries_AreSupported(TargetType type)
    {
        PlatformTargetSupport.GetUnsupportedReason(TargetPlatform.WebAssembly, CreateTarget(type)).Should().BeNull();
    }

    [Fact]
    public void SharedLibraries_StayFineOnOtherPlatforms()
    {
        PlatformTargetSupport.GetUnsupportedReason(TargetPlatform.Linux, CreateTarget(TargetType.SharedLibrary)).Should().BeNull();
    }

    [Fact]
    public void TargetSettings_ResolveFilesAgainstTheProject()
    {
        var root = Path.Combine(Path.GetTempPath(), "WasmProject");
        var settings = new WebAssemblyTargetSettings { ShellFile = "Web/shell.html", WebGpu = false };
        settings.PreloadFiles.Add(new WebAssemblyFile("Content", "/assets"));

        var generation = settings.ToCodeGeneration(root);

        generation.ShellFile.Should().Be(Path.GetFullPath(Path.Combine(root, "Web", "shell.html")));
        generation.PreloadFiles.Should().ContainSingle().Which.Should().Be(
            new WebAssemblyFile(Path.GetFullPath(Path.Combine(root, "Content")), "/assets"));
        generation.WebGpu.Should().BeFalse();
        generation.Threads.Should().BeTrue();
    }

    [Fact]
    public void Graph_LinksEveryModuleObjectIntoTheProgramSoSelfRegisteringPluginsStay()
    {
        var project = Path.Combine(Path.GetTempPath(), $"PlasmaBuildWasmGraph-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.Combine(project, "Source", "App"));
            Directory.CreateDirectory(Path.Combine(project, "Source", "Plugin"));
            File.WriteAllText(Path.Combine(project, "Source", "App", "Main.cpp"), "int main() { return 0; }\n");
            // Nothing refers to the plugin; only its static registrar runs. In an archive the linker would drop it.
            File.WriteAllText(Path.Combine(project, "Source", "Plugin", "Plugin.cpp"), "static int registered = 1;\n");
            var context = new BuildContext
            {
                Platform = TargetPlatform.WebAssembly,
                Architecture = TargetArchitecture.Wasm32,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = project,
                IntermediateDirectory = Path.Combine(project, "Intermediate"),
                OutputDirectory = Path.Combine(project, "Binaries"),
                LinkType = PlatformRegistry.Get(TargetPlatform.WebAssembly)!.DefaultLinkType,
                ParallelJobs = 1
            };
            var toolchain = new EmscriptenToolchain(
                new SDKInfo
                {
                    Version = "7.0.4",
                    InstallPath = "/emsdk/upstream/emscripten",
                    AdditionalPaths = new Dictionary<string, string>
                    {
                        [EmscriptenSDK.EmccKey] = "/emsdk/upstream/emscripten/emcc",
                        [EmscriptenSDK.EmxxKey] = "/emsdk/upstream/emscripten/em++",
                        [EmscriptenSDK.ClangKey] = "/emsdk/upstream/bin/clang++",
                        [EmscriptenSDK.LlvmArKey] = "/emsdk/upstream/bin/llvm-ar"
                    }
                },
                TargetArchitecture.Wasm32,
                compileWithEmcc: false,
                _ => "--target=wasm32-unknown-emscripten");
            var app = new AppModule(context);
            var plugin = new PluginModule(context);
            var target = new GameTarget(context) { Type = TargetType.Executable };
            target.WebAssemblySettings.WebGpu = false;
            target.WebAssemblySettings.HtmlShell = false;

            var graph = new ActionGraphBuilder(context, toolchain, new Sha256DigestCalculator()).Build(target, [app, plugin]);

            graph.Actions.Should().NotContain(action => action.Type == ActionType.Archive);
            var link = graph.Actions.Single(action => action.Type == ActionType.Link);
            link.Inputs.Select(input => Path.GetFileName(input.Path))
                .Should().Contain(name => name.StartsWith("Plugin", StringComparison.Ordinal) && name.EndsWith(".o", StringComparison.Ordinal));
            link.Outputs.Should().Contain(output => output.Path.EndsWith(".js", StringComparison.Ordinal));
            link.SideOutputs.Should().Contain(output => output.EndsWith(".wasm", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(project)) Directory.Delete(project, recursive: true);
        }
    }

    [Theory]
    [InlineData(BuildConfiguration.Shipping, true, true)]
    [InlineData(BuildConfiguration.Shipping, false, false)]
    [InlineData(BuildConfiguration.Development, true, false)]
    public void Shipping_UsesLinkTimeOptimizationByDefault(BuildConfiguration configuration, bool setting, bool expected)
    {
        var target = CreateTarget(TargetType.Executable, configuration);
        target.WebAssemblySettings.ShippingLinkTimeOptimization = setting;

        target.GetCodeGenerationSettings().LinkTimeOptimization.Should().Be(expected);
    }

    [Fact]
    public void Extension_ProvidesTheDeployer()
    {
        BuiltInPlatformExtensions.Deployers.Should().ContainSingle(deployer => deployer.Platform == TargetPlatform.WebAssembly)
            .Which.Should().BeOfType<WebAssemblyDeployer>();
    }

    private static GameTarget CreateTarget(TargetType type, BuildConfiguration configuration = BuildConfiguration.Development) => new(new BuildContext
    {
        Platform = TargetPlatform.WebAssembly,
        Architecture = TargetArchitecture.Wasm32,
        Configuration = configuration,
        ProjectRoot = Path.GetTempPath(),
        IntermediateDirectory = Path.Combine(Path.GetTempPath(), "Intermediate"),
        OutputDirectory = Path.Combine(Path.GetTempPath(), "Binaries")
    })
    {
        Type = type
    };

    private sealed class GameTarget(BuildContext context) : TargetRules(context);

    private sealed class AppModule : ModuleRules
    {
        public AppModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/App";
        }
    }

    private sealed class PluginModule : ModuleRules
    {
        public PluginModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/Plugin";
        }
    }
}
