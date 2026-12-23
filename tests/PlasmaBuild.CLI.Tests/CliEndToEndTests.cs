using System.Diagnostics;
using System.Text.Json;

namespace PlasmaBuild.CLI.Tests;

/// <summary>
/// Runs the command-line tool as a separate process on a small generated project.
/// </summary>
public sealed class CliEndToEndTests : IDisposable
{
    private const string WarningHeader = "#pragma once\ninline int Answer()\n{\n    int unused;\n    return 0;\n}\n";
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCliE2E-{Guid.NewGuid():N}");

    public CliEndToEndTests()
    {
        Write("Game.target.cs", Target("Game", "GameModule"));
        Write("Source/Game/Game.module.cs", Module("GameModule", "Source/Game"));
        Write("Source/Game/Public/Shared.h", WarningHeader);
        Write("Source/Game/Private/Main.cpp",
            "#include \"Shared.h\"\n#include <cstdio>\n#include <fstream>\n" +
            "int main(int argc, char** argv)\n{\n    std::ofstream(\"ran.txt\") << \"ran\";\n" +
            "    for (int i = 1; i < argc; ++i) std::printf(\"arg:%s\\n\", argv[i]);\n    return Answer() + argc + 10;\n}\n");
        Write("Source/Game/Private/Other.cpp", "#include \"Shared.h\"\nint Other() { return Answer(); }\n");
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [MsvcFact]
    public async Task Build_ReportsResultTraceAndWarnings_AndDryRunAndExplainNameTheChangedHeader()
    {
        var build = await RunAsync("build", "-c", "Development", "--result-json", "out/result.json", "--trace", "out/trace.json");

        build.ExitCode.Should().Be(0, build.Output);
        build.Lines.Count(line => line.Contains("C4101")).Should().Be(1, "the header's warning is shown once for both sources");
        using (var result = ReadJson("out/result.json"))
        {
            var root = result.RootElement;
            root.GetProperty("success").GetBoolean().Should().BeTrue();
            root.GetProperty("target").GetString().Should().Be("Game");
            root.GetProperty("counts").GetProperty("compiled").GetInt32().Should().Be(2);
            root.GetProperty("warnings").EnumerateArray().Count(warning => warning.GetProperty("code").GetString() == "C4101").Should().Be(1);
            root.GetProperty("outputs").EnumerateArray().Should().Contain(output => output.GetString()!.EndsWith("Game.exe"));
        }

        using (var trace = ReadJson("out/trace.json"))
        {
            var events = trace.RootElement.GetProperty("traceEvents").EnumerateArray().ToList();
            events.Count(e => e.GetProperty("ph").GetString() == "X" && e.GetProperty("cat").GetString() == "Compile").Should().Be(2);
            events.Should().Contain(e => e.GetProperty("ph").GetString() == "X" && e.GetProperty("cat").GetString() == "Link");
        }

        var upToDate = await RunAsync("build", "--dry-run");
        upToDate.ExitCode.Should().Be(0, upToDate.Output);
        upToDate.Lines[^1].Should().StartWith("Dry run: 0 of");

        var executable = Path.Combine(_root, "Binaries", "Windows_Development", "Game.exe");
        var linkedAt = File.GetLastWriteTimeUtc(executable);
        File.AppendAllText(Path.Combine(_root, "Source/Game/Public/Shared.h"), "// changed\n");

        var dryRun = await RunAsync("build", "--dry-run", "--result-json", "out/dry-run.json");
        dryRun.ExitCode.Should().Be(0, dryRun.Output);
        dryRun.Output.Should().Contain("nothing was executed");
        File.GetLastWriteTimeUtc(executable).Should().Be(linkedAt);
        using (var result = ReadJson("out/dry-run.json"))
        {
            var planned = result.RootElement.GetProperty("plannedActions").EnumerateArray().ToList();
            planned.Where(action => action.GetProperty("type").GetString() == "Compile")
                .Should().HaveCount(2)
                .And.OnlyContain(action => action.GetProperty("detail").GetString()!.EndsWith("Shared.h"));
            planned.Should().Contain(action => action.GetProperty("type").GetString() == "Link" &&
                action.GetProperty("reason").GetString() == "DependencyRebuilt");
        }

        var explain = await RunAsync("explain", "Game", "--file", "Source/Game/Public/Shared.h");
        explain.ExitCode.Should().Be(0, explain.Output);
        explain.Output.Should().Contain("run  Compile Main.cpp").And.Contain("run  Compile Other.cpp")
            .And.Contain("header changed: ").And.NotContain("Link");
    }

    [MsvcFact]
    public async Task RunDeployCleanAndRebuild_WorkOnTheHostPlatform()
    {
        (await RunAsync("build")).ExitCode.Should().Be(0);
        var workingDirectory = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;

        var run = await RunAsync("run", "Game", "--working-directory", "work", "--", "alpha", "--beta");
        run.ExitCode.Should().Be(13, run.Output);
        run.Lines.Should().Contain("arg:alpha").And.Contain("arg:--beta");
        File.Exists(Path.Combine(workingDirectory, "ran.txt")).Should().BeTrue();

        var deploy = await RunAsync("deploy", "Game", "-o", "out/deploy");
        deploy.ExitCode.Should().Be(0, deploy.Output);
        File.Exists(Path.Combine(_root, "out", "deploy", "Game.exe")).Should().BeTrue();

        var otherPlatform = Write("Binaries/Linux_Development/keep.txt", "");
        var rebuild = await RunAsync("rebuild");
        rebuild.ExitCode.Should().Be(0, rebuild.Output);
        File.Exists(otherPlatform).Should().BeTrue("rebuild without -p only cleans the host platform");

        var executable = Path.Combine(_root, "Binaries", "Windows_Development", "Game.exe");
        var clean = await RunAsync("clean", "Game");
        clean.ExitCode.Should().Be(0, clean.Output);
        File.Exists(executable).Should().BeFalse();
        Directory.Exists(Path.Combine(_root, "Intermediate", "Windows_Development", "Targets", "Game")).Should().BeFalse();
        File.Exists(otherPlatform).Should().BeTrue();

        (await RunAsync("clean", "Missing")).ExitCode.Should().Be(1);
    }

    [MsvcFact]
    public async Task FailedBuild_PrintsBuildFailedOnceAtTheEnd_AndQuietPrintsOnlyErrorsAndSummary()
    {
        Write("Game.target.cs", Target("Game", "GameModule", dependsOn: "Tool"));
        Write("Tool.target.cs", Target("Tool", "ToolModule"));
        Write("Source/Tool/Tool.module.cs", Module("ToolModule", "Source/Tool"));
        Write("Source/Tool/Private/Tool.cpp", "int main()\n{\n    return missing;\n}\n");

        var failed = await RunAsync("build", "Game", "--result-json", "out/result.json");

        failed.ExitCode.Should().Be(1);
        failed.Lines.Count(line => line.Contains("BUILD FAILED")).Should().Be(1, failed.Output);
        failed.Lines[^1].Should().StartWith("BUILD FAILED (1 error(s)");
        using (var result = ReadJson("out/result.json"))
        {
            var error = result.RootElement.GetProperty("errors").EnumerateArray().Single();
            error.GetProperty("code").GetString().Should().Be("C2065");
            error.GetProperty("file").GetString().Should().EndWith("Tool.cpp");
            error.GetProperty("line").GetInt32().Should().Be(3);
        }

        var quiet = await RunAsync("--quiet", "build", "Game");
        quiet.ExitCode.Should().Be(1);
        quiet.Lines.Should().HaveCount(2, quiet.Output);
        quiet.Lines[0].Should().Contain("Tool.cpp(3").And.Contain("error C2065");
        quiet.Lines[1].Should().StartWith("BUILD FAILED: Game - ");
    }

    [MsvcFact]
    public async Task Build_NamedTargetsSharingAnUnrelatedRuleFile_PlanTheirOwnModules()
    {
        WriteSharedTargets();

        foreach (var (name, source, otherSource) in new[] { ("Viewer", "Viewer.cpp", "Baker.cpp"), ("BakerTarget", "Baker.cpp", "Viewer.cpp") })
        {
            var dryRun = await RunAsync("build", name, "--dry-run", "--result-json", "out/dry-run.json");

            dryRun.ExitCode.Should().Be(0, dryRun.Output);
            using var result = ReadJson("out/dry-run.json");
            result.RootElement.GetProperty("target").GetString().Should().Be(name.Replace("Target", ""));
            var planned = result.RootElement.GetProperty("plannedActions").GetRawText();
            planned.Should().Contain(source).And.NotContain(otherSource).And.NotContain("Main.cpp");
        }

        var explain = await RunAsync("explain", "Baker");
        explain.ExitCode.Should().Be(0, explain.Output);
        explain.Output.Should().Contain("Baker.cpp").And.NotContain("Viewer.cpp");

        var generate = await RunAsync("generate", "compile-commands", "--target", "Viewer", "--platform", "Windows", "-o", "out/compile_commands.json");
        generate.ExitCode.Should().Be(0, generate.Output);
        File.ReadAllText(Path.Combine(_root, "out/compile_commands.json")).Should().Contain("Viewer.cpp").And.NotContain("Baker.cpp");
    }

    [Theory]
    [InlineData("build", "Missing", "--clean")]
    [InlineData("build", "ViewerModule", "--clean")]
    [InlineData("build", "Tools")]
    [InlineData("build", "Missing.target.cs", "--clean")]
    [InlineData("deploy", "Missing", "-o", "out/deploy")]
    [InlineData("generate", "compile-commands", "--target", "Missing", "--platform", "Windows")]
    [InlineData("unity", "check", "Missing")]
    public async Task UnknownTarget_WithSharedRuleFile_FailsWithoutCleaningOrSelectingAnother(params string[] args)
    {
        WriteSharedTargets();
        var kept = Write("Binaries/Windows_Development/keep.txt", "");

        var result = await RunAsync(args);

        result.ExitCode.Should().Be(1, result.Output);
        result.Output.Should().Contain("not found");
        File.Exists(kept).Should().BeTrue();
    }

    [Fact]
    public async Task UnknownTarget_InAProjectWithoutModules_Fails()
    {
        Directory.Delete(Path.Combine(_root, "Source"), recursive: true);

        var result = await RunAsync("build", "Missing");

        result.ExitCode.Should().Be(1, result.Output);
        result.Output.Should().Contain("Target 'Missing' not found.");
    }

    [Fact]
    public async Task InvalidConfiguration_ListsTheValidValues()
    {
        var result = await RunAsync("build", "-c", "Develop");

        result.ExitCode.Should().Be(1);
        result.Output.Should().Contain("Invalid configuration 'Develop'. Valid values: Debug, Development, Release, Shipping.");
    }

    [Fact]
    public async Task NewerMinimumVersion_StopsBeforeCompilingRules()
    {
        Write("plasmabuild.json", "{ \"minimumVersion\": \"999.0.0\" }");

        var result = await RunAsync("build");

        result.ExitCode.Should().Be(1);
        result.Output.Should().Contain("This workspace requires PlasmaBuild 999.0.0 or newer");
    }

    [Fact]
    public async Task Inspect_ReportsTheResolvedGraph()
    {
        Write("Main.workspace.cs",
            "using PlasmaBuild.Core.Configuration;\nusing PlasmaBuild.Core.Rules;\n" +
            "public class MainWorkspace : WorkspaceRules\n{\n    public MainWorkspace(BuildContext context) : base(context)\n    {\n" +
            "        TargetNames.Add(\"Game\");\n    }\n}\n");
        Write("Source/Orphan/Orphan.module.cs", Module("OrphanModule", "Source/Orphan"));

        var result = await RunAsync("inspect");

        result.ExitCode.Should().Be(0, result.Output);
        using var document = JsonDocument.Parse(result.Output[result.Output.IndexOf('{')..]);
        var root = document.RootElement;
        root.GetProperty("schemaVersion").GetInt32().Should().Be(2);
        root.GetProperty("unusedTargets").EnumerateArray().Should().BeEmpty();
        root.GetProperty("unusedModules").EnumerateArray().Select(name => name.GetString()).Should().Equal("OrphanModule");

        var game = root.GetProperty("targets").EnumerateArray().Single(target => target.GetProperty("name").GetString() == "Game");
        var resolved = game.GetProperty("resolved");
        resolved.GetProperty("buildOrder").EnumerateArray().Select(name => name.GetString()).Should().Equal("Game");
        resolved.GetProperty("compiledModules").EnumerateArray().Select(name => name.GetString()).Should().Equal("GameModule");
        resolved.GetProperty("error").ValueKind.Should().Be(JsonValueKind.Null);

        var workspace = root.GetProperty("workspaces").EnumerateArray().Single();
        workspace.GetProperty("resolved").GetProperty("buildTargets").EnumerateArray().Select(name => name.GetString()).Should().Equal("Game");

        var module = root.GetProperty("modules").EnumerateArray().Single(item => item.GetProperty("name").GetString() == "GameModule");
        module.GetProperty("resolved").GetProperty("compiledInto").EnumerateArray().Select(name => name.GetString()).Should().Equal("Game");
    }

    private void WriteSharedTargets()
    {
        var viewer = Target("Viewer", "ViewerModule");
        Write("Tools.target.cs", viewer + Target("Baker", "BakerModule").Replace("using PlasmaBuild.Core.Configuration;\nusing PlasmaBuild.Core.Rules;\n", ""));
        foreach (var name in new[] { "Viewer", "Baker" })
        {
            Write($"Source/{name}/{name}.module.cs", Module($"{name}Module", $"Source/{name}"));
            Write($"Source/{name}/Private/{name}.cpp", "int main() { return 0; }\n");
        }
    }

    private static string Target(string name, string module, string? dependsOn = null) =>
        "using PlasmaBuild.Core.Configuration;\nusing PlasmaBuild.Core.Rules;\n" +
        $"public class {name}Target : TargetRules\n{{\n    public {name}Target(BuildContext context) : base(context)\n    {{\n" +
        "        Type = TargetType.Executable;\n        UseUnityBuild = false;\n" +
        $"        ExtraModules.Add(\"{module}\");\n" +
        (dependsOn == null ? "" : $"        TargetDependencies.Add(\"{dependsOn}\");\n") +
        "    }\n}\n";

    private static string Module(string name, string sourceDirectory) =>
        "using PlasmaBuild.Core.Configuration;\nusing PlasmaBuild.Core.Rules;\n" +
        $"public class {name} : ModuleRules\n{{\n    public {name}(BuildContext context) : base(context)\n    {{\n" +
        $"        Type = ModuleType.Runtime;\n        Language = ModuleLanguage.Cpp;\n        SourceDirectory = \"{sourceDirectory}\";\n" +
        "        PublicIncludePaths.Add(\"Public\");\n    }\n}\n";

    private string Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private JsonDocument ReadJson(string relativePath) => JsonDocument.Parse(File.ReadAllText(Path.Combine(_root, relativePath)));

    private async Task<CliResult> RunAsync(params string[] args)
    {
        var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "plasmabuild.dll"));
        foreach (var argument in args)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["NO_COLOR"] = "1";
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await process.WaitForExitAsync(timeout.Token);
        return new CliResult(process.ExitCode, await output + await error);
    }

    private sealed record CliResult(int ExitCode, string Output)
    {
        public IReadOnlyList<string> Lines { get; } =
            Output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Trim().Length > 0).ToList();
    }
}
