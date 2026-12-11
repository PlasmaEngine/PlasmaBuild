// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Optimizations;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Project generators build action graphs to read compile commands. Those graphs must leave a real build's
/// response files, PCH translation units and timestamps alone, or the next real build relinks or recompiles.
/// </summary>
public sealed class ActionGraphBuilderGenerationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildGenerationTests-{Guid.NewGuid():N}");

    [Fact]
    public void GenerationOnly_LeavesRealBuildFilesAndTimestampsUntouched()
    {
        var context = CreateContext(unity: true);
        var module = CreateModule(context, "A.cpp", "B.cpp", "C.cpp");
        var realGraph = CreateBuilder(context, unity: true, isolate: true).Build(new TestTarget(context), [module]);
        var linkResponseFile = realGraph.Actions.Single(action => action.Type == ActionType.Link)
            .Inputs.Single(input => input.Path.EndsWith(".link.rsp", StringComparison.Ordinal)).Path;
        var before = SnapshotFiles();
        foreach (var path in before.Keys)
        {
            File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        }

        before = SnapshotFiles();

        // A generator builds without unity or target isolation, so its object list differs from the real build's.
        var generationContext = CreateContext(unity: false);
        var generationGraph = new ActionGraphBuilder(generationContext, CreateToolchain(), new Sha256DigestCalculator())
        {
            GenerationOnly = true
        }.Build(new TestTarget(generationContext), [module]);

        SnapshotFiles().Should().BeEquivalentTo(before);
        File.ReadAllText(linkResponseFile).Should().Contain("Unity");
        generationGraph.Actions.Should().Contain(action => action.Type == ActionType.Link);
    }

    [Fact]
    public void GenerationOnly_KeepsCompileArgumentsReadableWithoutResponseFiles()
    {
        var context = CreateContext(unity: false);
        var module = CreateModule(context, "Main.cpp");
        module.PrecompiledHeaderFile = "Pch.h";
        File.WriteAllText(Path.Combine(_root, "Source", "Pch.h"), "#pragma once\n");

        var graph = new ActionGraphBuilder(context, CreateToolchain(), new Sha256DigestCalculator())
        {
            GenerationOnly = true
        }.Build(new TestTarget(context), [module]);

        var compile = graph.Actions.Single(action => action.Type == ActionType.Compile);
        var command = CompileCommandsGenerator.ReadCompileCommand(compile);
        command.Should().NotBeNull();
        command!.Value.SourceFile.Should().Be(Path.Combine(_root, "Source", "Main.cpp"));
        command.Value.Arguments.Should().Contain("/c").And.Contain(argument => argument.StartsWith("/Yu", StringComparison.Ordinal));
        graph.Actions.SelectMany(action => action.Inputs).Should().NotContain(input => input.Path.EndsWith(".rsp", StringComparison.Ordinal));
        Directory.Exists(Path.Combine(_root, "Intermediate")).Should().BeFalse();
        Directory.Exists(Path.Combine(_root, "Binaries")).Should().BeFalse();
    }

    private Dictionary<string, (DateTime Timestamp, string Content)> SnapshotFiles() =>
        new[] { "Intermediate", "Binaries" }
            .Select(folder => Path.Combine(_root, folder))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            .ToDictionary(path => path, path => (File.GetLastWriteTimeUtc(path), File.ReadAllText(path)));

    private BuildContext CreateContext(bool unity) => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries"),
        UseUnityBuild = unity,
        ParallelJobs = 2
    };

    private TestModule CreateModule(BuildContext context, params string[] sources)
    {
        foreach (var source in sources)
        {
            var path = Path.Combine(_root, "Source", source);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"// {source}\n");
        }

        return new TestModule(context) { SourceDirectory = "Source" };
    }

    private static ActionGraphBuilder CreateBuilder(BuildContext context, bool unity, bool isolate) =>
        new(context, CreateToolchain(), new Sha256DigestCalculator(), unity ? new UnityBuildGenerator() : null, isolate);

    private static IToolchain CreateToolchain()
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new MsvcCommandBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-cl.exe");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-link.exe");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return toolchain.Object;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);

    private sealed class TestTarget : TargetRules
    {
        public TestTarget(BuildContext context) : base(context)
        {
            UseAdaptiveUnityBuild = false;
        }
    }
}
