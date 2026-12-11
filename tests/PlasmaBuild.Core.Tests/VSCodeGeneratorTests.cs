// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Json.Nodes;

namespace PlasmaBuild.Core.Tests;

public sealed class VSCodeGeneratorTests : IDisposable
{
    private static readonly VSCodeToolchain Msvc = new()
    {
        CompilerPath = @"C:\VS\VC\Tools\MSVC\14.50\bin\Hostx64\x64\cl.exe",
        WindowsSdkVersion = "10.0.26100.0"
    };

    private static readonly VSCodeToolchain Clang = new() { CompilerPath = "/usr/bin/clang++" };

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildVSCode-{Guid.NewGuid():N}");

    public VSCodeGeneratorTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Source", "Game", "Public"));
    }

    [Fact]
    public async Task GenerateAsync_WritesAnIntelliSenseConfigurationPerBuildConfiguration()
    {
        await GenerateAsync(Msvc, TargetPlatform.Windows);

        var configurations = ReadArray("c_cpp_properties.json", "configurations");
        configurations.Select(entry => (string?)entry!["name"])
            .Should().Equal("PlasmaBuild Debug", "PlasmaBuild Development", "PlasmaBuild Release", "PlasmaBuild Shipping");

        var debug = configurations[0]!;
        Strings(debug["defines"]).Should().Contain(["PLASMABUILD_DEBUG=1", "PLASMABUILD_WINDOWS=1", "GAME_PUBLIC=1", "GAME_Debug=1"])
            .And.NotContain("GAME_Development=1");
        Strings(debug["includePath"]).Should().Contain(["${workspaceFolder}/Source/Game", "${workspaceFolder}/Source/Game/Public"]);
        ((string?)debug["compilerPath"]).Should().Be("C:/VS/VC/Tools/MSVC/14.50/bin/Hostx64/x64/cl.exe");
        ((string?)debug["windowsSdkVersion"]).Should().Be("10.0.26100.0");
        ((string?)debug["intelliSenseMode"]).Should().Be("windows-msvc-x64");
        ((string?)debug["cppStandard"]).Should().Be("c++20");
        ((int?)ReadObject("c_cpp_properties.json")["version"]).Should().Be(4);
    }

    [Fact]
    public async Task GenerateAsync_Msvc_TasksUseVisualStudioDiagnosticsAndLaunchUsesTheWindowsDebugger()
    {
        await GenerateAsync(Msvc, TargetPlatform.Windows);

        var build = ReadArray("tasks.json", "tasks").Single(task => (string?)task!["label"] == "PlasmaBuild: Build Game (Debug)")!;
        Strings(build["args"]).Should().Equal(
            "build", "Game", "-p", "Windows", "-a", "X64", "-c", "Debug", "--diagnostics-format", "visualstudio", "--no-color");
        Strings(build["problemMatcher"]).Should().Equal("$msCompile");

        var launch = ReadArray("launch.json", "configurations").Single(entry => (string?)entry!["name"] == "Game (Development)")!;
        ((string?)launch["type"]).Should().Be("cppvsdbg");
        ((string?)launch["program"]).Should().Be("${workspaceFolder}/Binaries/Windows_Development/Game.exe");
        ((string?)launch["preLaunchTask"]).Should().Be("PlasmaBuild: Build Game (Development)");
    }

    [Fact]
    public async Task GenerateAsync_Clang_TasksUseClangDiagnosticsAndLaunchUsesGdb()
    {
        await GenerateAsync(Clang, TargetPlatform.Linux, TargetArchitecture.ARM64);

        var configuration = ReadArray("c_cpp_properties.json", "configurations")[0]!;
        ((string?)configuration["intelliSenseMode"]).Should().Be("linux-clang-arm64");
        configuration["windowsSdkVersion"].Should().BeNull();

        var build = ReadArray("tasks.json", "tasks").Single(task => (string?)task!["label"] == "PlasmaBuild: Build Game (Debug)")!;
        Strings(build["args"]).Should().ContainInConsecutiveOrder("--diagnostics-format", "clang");
        Strings(build["problemMatcher"]).Should().Equal("$gcc");

        var launch = ReadArray("launch.json", "configurations").Single(entry => (string?)entry!["name"] == "Game (Debug)")!;
        ((string?)launch["type"]).Should().Be("cppdbg");
        ((string?)launch["MIMode"]).Should().Be("gdb");
        ((string?)launch["program"]).Should().Be("${workspaceFolder}/Binaries/Linux_Debug/Game");
    }

    [Fact]
    public async Task GenerateAsync_WebAssembly_TargetsWasm32AndLaunchesThroughPlasmaBuildRun()
    {
        await GenerateAsync(new VSCodeToolchain { CompilerPath = "/emsdk/upstream/bin/clang++" }, TargetPlatform.WebAssembly, TargetArchitecture.Wasm32);

        var configuration = ReadArray("c_cpp_properties.json", "configurations")[0]!;
        ((string?)configuration["intelliSenseMode"]).Should().Be("clang-x86");
        Strings(configuration["compilerArgs"]).Should().Equal("--target=wasm32-unknown-emscripten");
        Strings(configuration["defines"]).Should().Contain("PLASMABUILD_WEBASSEMBLY=1");

        var launch = ReadArray("launch.json", "configurations").Single(entry => (string?)entry!["name"] == "Game (Shipping)")!;
        ((string?)launch["type"]).Should().Be("node-terminal");
        ((string?)launch["command"]).Should().EndWith("run Game -c Shipping --platform WebAssembly --arch Wasm32");
        ((string?)launch["preLaunchTask"]).Should().Be("PlasmaBuild: Build Game (Shipping)");
        launch["program"].Should().BeNull();
    }

    [Fact]
    public async Task GenerateAsync_DefaultBuildTaskIsTheFirstTargetInDevelopment()
    {
        await GenerateAsync(Msvc, TargetPlatform.Windows);

        var defaults = ReadArray("tasks.json", "tasks")
            .Where(task => task!["group"] is JsonObject group && (bool?)group["isDefault"] == true)
            .Select(task => (string?)task!["label"])
            .ToList();
        defaults.Should().Equal("PlasmaBuild: Build Game (Development)");
    }

    [Fact]
    public async Task GenerateAsync_KeepsEntriesOfTheUserAndReplacesGeneratedOnes()
    {
        var vscode = Directory.CreateDirectory(Path.Combine(_root, ".vscode")).FullName;
        File.WriteAllText(Path.Combine(vscode, "tasks.json"), """
            {
                // Comments and trailing commas are allowed in VS Code settings.
                "version": "2.0.0",
                "tasks": [
                    { "label": "Lint", "type": "shell", "command": "lint", "group": { "kind": "build", "isDefault": true } },
                    { "label": "PlasmaBuild: Build Removed (Debug)", "type": "process", "command": "plasmabuild" },
                ],
            }
            """);
        File.WriteAllText(Path.Combine(vscode, "launch.json"), """
            {
                "version": "0.2.0",
                "configurations": [
                    { "name": "Attach", "type": "cppvsdbg", "request": "attach" },
                    { "name": "Removed (Debug)", "type": "cppvsdbg", "request": "launch", "preLaunchTask": "PlasmaBuild: Build Removed (Debug)" }
                ],
                "compounds": []
            }
            """);
        File.WriteAllText(Path.Combine(vscode, "c_cpp_properties.json"), """
            { "configurations": [ { "name": "Mine" }, { "name": "PlasmaBuild Debug", "defines": ["STALE"] } ], "version": 4, "env": { "Root": "/x" } }
            """);

        await GenerateAsync(Msvc, TargetPlatform.Windows);
        var firstRun = File.ReadAllText(Path.Combine(vscode, "tasks.json"));
        await GenerateAsync(Msvc, TargetPlatform.Windows);

        var tasks = ReadArray("tasks.json", "tasks").Select(task => (string?)task!["label"]).ToList();
        tasks.Should().Contain("Lint").And.Contain("PlasmaBuild: Build Game (Debug)").And.NotContain("PlasmaBuild: Build Removed (Debug)");
        tasks.Should().OnlyHaveUniqueItems();
        ReadArray("tasks.json", "tasks").Count(task => task!["group"] is JsonObject group && (bool?)group["isDefault"] == true)
            .Should().Be(1, "the user's default build task stays the only default");
        File.ReadAllText(Path.Combine(vscode, "tasks.json")).Should().Be(firstRun);

        var launch = ReadObject("launch.json");
        ((JsonArray)launch["configurations"]!).Select(entry => (string?)entry!["name"]).Should().Contain("Attach").And.NotContain("Removed (Debug)");
        launch["compounds"].Should().NotBeNull();

        var properties = ReadObject("c_cpp_properties.json");
        ((JsonArray)properties["configurations"]!).Select(entry => (string?)entry!["name"])
            .Should().Equal("PlasmaBuild Debug", "PlasmaBuild Development", "PlasmaBuild Release", "PlasmaBuild Shipping", "Mine");
        Strings(properties["configurations"]![0]!["defines"]).Should().NotContain("STALE");
        ((string?)properties["env"]!["Root"]).Should().Be("/x");
    }

    [Fact]
    public async Task GenerateAsync_InvalidSettingsFile_ThrowsAndWritesNothing()
    {
        var vscode = Directory.CreateDirectory(Path.Combine(_root, ".vscode")).FullName;
        File.WriteAllText(Path.Combine(vscode, "launch.json"), "{ \"configurations\": [ ");

        var generate = () => GenerateAsync(Msvc, TargetPlatform.Windows);

        await generate.Should().ThrowAsync<InvalidOperationException>().WithMessage("*launch.json is not valid JSON*");
        File.Exists(Path.Combine(vscode, "tasks.json")).Should().BeFalse();
        File.Exists(Path.Combine(vscode, "c_cpp_properties.json")).Should().BeFalse();
    }

    [Fact]
    public async Task GenerateAsync_CreatesTheWorkspaceFileOnce()
    {
        var workspace = await GenerateAsync(Msvc, TargetPlatform.Windows);
        File.WriteAllText(workspace, "{ \"folders\": [ { \"path\": \".\" } ], \"settings\": { \"editor.tabSize\": 4 } }");

        await GenerateAsync(Msvc, TargetPlatform.Windows);

        workspace.Should().Be(Path.Combine(_root, "Game.code-workspace"));
        File.ReadAllText(workspace).Should().Contain("editor.tabSize");
    }

    [Fact]
    public async Task GenerateAsync_WithoutToolchain_LeavesTheCompilerToTheExtension()
    {
        await GenerateAsync(new VSCodeToolchain(), TargetPlatform.Linux);

        var configuration = ReadArray("c_cpp_properties.json", "configurations")[0]!;
        configuration["compilerPath"].Should().BeNull();
        ((string?)configuration["intelliSenseMode"]).Should().Be("linux-clang-x64");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private Task<string> GenerateAsync(
        VSCodeToolchain toolchain,
        TargetPlatform platform,
        TargetArchitecture architecture = TargetArchitecture.X64)
    {
        var configurations = Enum.GetValues<BuildConfiguration>().Select(configuration =>
        {
            var context = new BuildContext
            {
                Platform = platform,
                Architecture = architecture,
                Configuration = configuration,
                ProjectRoot = _root,
                IntermediateDirectory = Path.Combine(_root, "Intermediate", $"{platform}_{configuration}"),
                OutputDirectory = Path.Combine(_root, "Binaries", $"{platform}_{configuration}")
            };
            var module = new GameModule(context);
            module.PublicDefinitions.Add("GAME_PUBLIC=1");
            module.PrivateDefinitions.Add($"GAME_{configuration}=1");
            return new VSCodeConfiguration
            {
                Context = context,
                Targets = [new VSCodeTarget { Target = new GameTarget(context), Modules = [module] }]
            };
        }).ToList();

        return new VSCodeGenerator(_root, toolchain).GenerateAsync("Game", configurations);
    }

    private JsonObject ReadObject(string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(_root, ".vscode", file)))!.AsObject();

    private JsonArray ReadArray(string file, string property) => ReadObject(file)[property]!.AsArray();

    private static IEnumerable<string?> Strings(JsonNode? node) => node!.AsArray().Select(value => (string?)value);

    private sealed class GameModule : ModuleRules
    {
        public GameModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/Game";
        }
    }

    private sealed class GameTarget(BuildContext context) : TargetRules(context);
}
