// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// A pre-build step that runs again must only recompile the actions that consume its declared outputs.
/// </summary>
public sealed class PreBuildStepDependencyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildPreBuildTests-{Guid.NewGuid():N}");

    [Fact]
    public void IsUpToDate_OrderOnlyDependencyThatRan_DoesNotMakeDependentStale()
    {
        var (graph, step, compile) = CreateStepAndCompile(orderOnly: true);

        step.Status = ActionStatus.Completed;

        graph.IsOrderOnlyDependency(compile, step).Should().BeTrue();
        compile.Dependencies.Should().Contain(step);
        graph.IsUpToDate(compile).Should().BeTrue();
    }

    [Fact]
    public void IsUpToDate_FullDependencyThatRan_MakesDependentStale()
    {
        var (graph, step, compile) = CreateStepAndCompile(orderOnly: false);

        step.Status = ActionStatus.Completed;

        graph.IsOrderOnlyDependency(compile, step).Should().BeFalse();
        graph.IsUpToDate(compile).Should().BeFalse();
    }

    [Fact]
    public void IsUpToDate_OrderOnlyDependencyWithMissingOutput_DoesNotMakeDependentStale()
    {
        var (graph, step, compile) = CreateStepAndCompile(orderOnly: true);

        File.Delete(step.Outputs.Single().Path);

        graph.IsUpToDate(compile).Should().BeTrue();
    }

    [Fact]
    public void GetReadyActions_OrderOnlyDependency_StillOrdersExecution()
    {
        var (graph, step, compile) = CreateStepAndCompile(orderOnly: true);

        graph.GetReadyActions().Should().ContainSingle().Which.Should().Be(step);
        step.Status = ActionStatus.Completed;
        graph.GetReadyActions().Should().ContainSingle().Which.Should().Be(compile);
    }

    [Fact]
    public void Build_PreBuildStep_IsFullDependencyOnlyOfActionsConsumingItsOutputs()
    {
        var context = CreateContext();
        var generatedHeader = Path.Combine(_root, "Source", "Generated.h");
        var generatedSource = Path.Combine(_root, "Source", "GeneratedTable.cpp");
        WriteSource("Uses.cpp", "#include \"Generated.h\"\n");
        WriteSource("Plain.cpp", "int Plain() { return 0; }\n");
        WriteSource("Generated.h", "#pragma once\n");
        WriteSource("Generator.input", "input\n");
        var module = new TestModule(context) { SourceDirectory = "Source", UseUnityBuild = false };
        var target = CreateTarget(context, generatedHeader, generatedSource);

        // The first build has no compiler reports; the second reads what the compiler reported for each object.
        var bootstrap = Build(context, target, module);
        WriteDependencyReport(FindCompile(bootstrap, "Uses.cpp"), Path.Combine(_root, "Source", "Uses.cpp"), generatedHeader);
        WriteDependencyReport(FindCompile(bootstrap, "Plain.cpp"), Path.Combine(_root, "Source", "Plain.cpp"));

        var graph = Build(context, target, module);
        var step = graph.Actions.Single(action => action.Type == ActionType.Custom);

        graph.IsOrderOnlyDependency(FindCompile(graph, "Uses.cpp"), step).Should().BeFalse();
        graph.IsOrderOnlyDependency(FindCompile(graph, "GeneratedTable.cpp"), step).Should().BeFalse();
        graph.IsOrderOnlyDependency(FindCompile(graph, "Plain.cpp"), step).Should().BeTrue();
        graph.IsOrderOnlyDependency(graph.Actions.Single(action => action.Type == ActionType.Link), step).Should().BeFalse();
        graph.Actions.Where(action => action != step).Should().OnlyContain(action => action.Dependencies.Contains(step));
    }

    [Fact]
    public void Build_PreBuildStepThatRunsAgain_RecompilesOnlyConsumers()
    {
        var context = CreateContext();
        var generatedHeader = Path.Combine(_root, "Source", "Generated.h");
        var usesSource = WriteSource("Uses.cpp", "#include \"Generated.h\"\n");
        var plainSource = WriteSource("Plain.cpp", "int Plain() { return 0; }\n");
        WriteSource("Generated.h", "#pragma once\n");
        WriteSource("Generator.input", "input\n");
        var module = new TestModule(context) { SourceDirectory = "Source", UseUnityBuild = false };
        var target = CreateTarget(context, generatedHeader);

        var bootstrap = Build(context, target, module);
        WriteDependencyReport(FindCompile(bootstrap, "Uses.cpp"), usesSource, generatedHeader);
        WriteDependencyReport(FindCompile(bootstrap, "Plain.cpp"), plainSource);
        var previous = Build(context, target, module);
        foreach (var action in previous.Actions)
        {
            action.CommitIncrementalInputState();
        }

        var graph = Build(context, target, module);
        var old = DateTime.UtcNow.AddMinutes(-10);
        foreach (var input in graph.Actions.SelectMany(action => action.Inputs).Where(input => File.Exists(input.Path)))
        {
            File.SetLastWriteTimeUtc(input.Path, old);
        }

        foreach (var output in graph.Actions.SelectMany(action => action.Outputs))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output.Path)!);
            File.WriteAllText(output.Path, "output");
            File.SetLastWriteTimeUtc(output.Path, DateTime.UtcNow.AddMinutes(-5));
        }

        // The generator ran again (its input changed) and rewrote the header it declares.
        graph.Actions.Single(action => action.Type == ActionType.Custom).Status = ActionStatus.Completed;

        graph.IsUpToDate(FindCompile(graph, "Plain.cpp")).Should().BeTrue();
        graph.IsUpToDate(FindCompile(graph, "Uses.cpp")).Should().BeFalse();
    }

    private (ActionGraph Graph, BuildAction Step, BuildAction Compile) CreateStepAndCompile(bool orderOnly)
    {
        Directory.CreateDirectory(_root);
        var source = Path.Combine(_root, "Source.cpp");
        var generated = Path.Combine(_root, "Generated.h");
        var output = Path.Combine(_root, "Source.obj");
        File.WriteAllText(source, "source");
        File.WriteAllText(generated, "generated");
        File.WriteAllText(output, "object");
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(-10));
        File.SetLastWriteTimeUtc(generated, DateTime.UtcNow.AddMinutes(-10));
        File.SetLastWriteTimeUtc(output, DateTime.UtcNow.AddMinutes(-5));

        var step = CreateAction("step", ActionType.Custom, [], [generated]);
        var compile = CreateAction("compile", ActionType.Compile, [source], [output]);
        var graph = new ActionGraph();
        graph.AddAction(step);
        graph.AddAction(compile);
        if (orderOnly)
        {
            graph.AddOrderOnlyDependency(compile, step);
        }
        else
        {
            graph.AddDependency(compile.Id, step.Id);
        }

        return (graph, step, compile);
    }

    private static BuildAction CreateAction(string id, ActionType type, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs) => new()
    {
        Id = id,
        Type = type,
        Description = id,
        CommandLine = id,
        WorkingDirectory = Path.GetTempPath(),
        Inputs = inputs.Select(path => new FileItem { Path = path }).ToList(),
        Outputs = outputs.Select(path => new FileItem { Path = path }).ToList()
    };

    private BuildContext CreateContext() => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries"),
        UseUnityBuild = false,
        ParallelJobs = 2
    };

    private TestTarget CreateTarget(BuildContext context, params string[] outputs)
    {
        var target = new TestTarget(context);
        target.PreBuildSteps.Add(new BuildStep
        {
            Description = "Generate",
            Command = "generate",
            Inputs = [Path.Combine(_root, "Source", "Generator.input")],
            Outputs = outputs.ToList()
        });
        return target;
    }

    private string WriteSource(string name, string content)
    {
        var path = Path.Combine(_root, "Source", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static BuildAction FindCompile(ActionGraph graph, string sourceName) =>
        graph.Actions.Single(action => action.Type == ActionType.Compile && action.Description == $"Compile {sourceName}");

    private static void WriteDependencyReport(BuildAction compile, string source, params string[] includes)
    {
        var path = $"{compile.Outputs.Single().Path}.deps.json";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new
        {
            Version = "1.2",
            Data = new { Source = source, Includes = includes }
        }));
    }

    private static ActionGraph Build(BuildContext context, TargetRules target, ModuleRules module)
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new MsvcCommandBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-cl.exe");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-link.exe");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(target, [module]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);

    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
