using PlasmaBuild.Core.Graph;

namespace PlasmaBuild.Core.Tests;

public sealed class OutOfDateReasonTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildOutOfDateTests-{Guid.NewGuid():N}");
    private readonly DateTime _old = DateTime.UtcNow.AddHours(-2);
    private readonly DateTime _new = DateTime.UtcNow.AddHours(-1);

    public OutOfDateReasonTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void GetOutOfDateReason_UpToDateAction_ReturnsNull()
    {
        var (graph, action) = Single(Input("a.cpp", _old), Output("a.obj", _new));

        graph.GetOutOfDateReason(action).Should().BeNull();
        graph.IsUpToDate(action).Should().BeTrue();
    }

    [Fact]
    public void GetOutOfDateReason_NoOutputs_AlwaysRuns()
    {
        var graph = new ActionGraph();
        var action = Action("hook", [], []);
        graph.AddAction(action);

        graph.GetOutOfDateReason(action)!.Kind.Should().Be(OutOfDateReasonKind.NoOutputs);
        graph.IsUpToDate(action).Should().BeFalse();
    }

    [Fact]
    public void GetOutOfDateReason_MissingOutput_NamesTheOutput()
    {
        var output = new FileItem { Path = Path.Combine(_root, "missing.obj") };
        var (graph, action) = Single(Input("a.cpp", _old), output);

        var reason = graph.GetOutOfDateReason(action)!;

        reason.Kind.Should().Be(OutOfDateReasonKind.MissingOutput);
        reason.Path.Should().Be(output.Path);
        reason.Describe(_root).Should().Be("output missing: missing.obj");
    }

    [Fact]
    public void GetOutOfDateReason_MissingInput_NamesTheInput()
    {
        var input = new FileItem { Path = Path.Combine(_root, "gone.cpp") };
        var (graph, action) = Single(input, Output("a.obj", _new));

        var reason = graph.GetOutOfDateReason(action)!;

        reason.Kind.Should().Be(OutOfDateReasonKind.MissingInput);
        reason.Path.Should().Be(input.Path);
    }

    [Fact]
    public void GetOutOfDateReason_NewerInput_NamesTheNewestInput()
    {
        var graph = new ActionGraph();
        var older = Input("older.h", _old);
        var newest = Input("newest.cpp", DateTime.UtcNow);
        var action = Action("compile", [older, newest], [Output("a.obj", _new)]);
        graph.AddAction(action);

        var reason = graph.GetOutOfDateReason(action)!;

        reason.Kind.Should().Be(OutOfDateReasonKind.NewerInput);
        reason.Path.Should().Be(newest.Path);
        graph.IsUpToDate(action).Should().BeFalse();
    }

    [Fact]
    public void GetOutOfDateReason_NewerDependencyOutput_NamesThatOutput()
    {
        var graph = new ActionGraph();
        var library = Output("lib.lib", DateTime.UtcNow);
        var archive = Action("archive", [], [library]);
        var link = Action("link", [], [Output("app.exe", _new)]);
        graph.AddAction(archive);
        graph.AddAction(link);
        graph.AddDependency(link.Id, archive.Id);

        var reason = graph.GetOutOfDateReason(link)!;

        reason.Kind.Should().Be(OutOfDateReasonKind.NewerInput);
        reason.Path.Should().Be(library.Path);
    }

    [Fact]
    public void GetOutOfDateReason_DependencyRanThisBuild_ReportsDependency()
    {
        var graph = new ActionGraph();
        var compile = Action("compile", [], [Output("a.obj", _old)]);
        var link = Action("link", [], [Output("app.exe", _new)]);
        graph.AddAction(compile);
        graph.AddAction(link);
        graph.AddDependency(link.Id, compile.Id);
        compile.Status = ActionStatus.Completed;

        var reason = graph.GetOutOfDateReason(link)!;

        reason.Kind.Should().Be(OutOfDateReasonKind.DependencyRebuilt);
        reason.Dependency.Should().BeSameAs(compile);
        reason.Describe().Should().Be("dependency re-ran: compile");
    }

    [Theory]
    [InlineData(false, null, OutOfDateReasonKind.CommandChanged)]
    [InlineData(true, null, OutOfDateReasonKind.NoDependencyInformation)]
    [InlineData(true, "new state", OutOfDateReasonKind.ContentChanged)]
    public void GetOutOfDateReason_ForcedInput_ClassifiesTheChange(bool ignoreTimestamp, string? pendingState, OutOfDateReasonKind expected)
    {
        var forced = new FileItem
        {
            Path = Path.Combine(_root, ignoreTimestamp ? "a.obj.inputs.state" : "a.compile.rsp"),
            ForceOutOfDate = true,
            IgnoreTimestamp = ignoreTimestamp,
            PendingContentState = pendingState
        };
        var graph = new ActionGraph();
        var action = Action("compile", [Input("a.cpp", _old), forced], [Output("a.obj", _new)]);
        graph.AddAction(action);

        var reason = graph.GetOutOfDateReason(action)!;

        reason.Kind.Should().Be(expected);
        reason.Path.Should().Be(forced.Path);
        graph.IsUpToDate(action).Should().BeFalse();
    }

    [Fact]
    public void Plan_PropagatesRebuildsToDependentsWithoutChangingStatus()
    {
        var graph = new ActionGraph();
        var compile = Action("compile", [Input("a.cpp", DateTime.UtcNow)], [Output("a.obj", _old)]);
        var link = Action("link", [], [Output("app.exe", DateTime.UtcNow.AddMinutes(1))]);
        var unrelated = Action("other", [Input("b.cpp", _old)], [Output("b.obj", _new)]);
        graph.AddAction(compile);
        graph.AddAction(link);
        graph.AddAction(unrelated);
        graph.AddDependency(link.Id, compile.Id);

        var plan = ActionGraphPlan.Create(graph);

        plan.Single(item => item.Action == compile).Reason!.Kind.Should().Be(OutOfDateReasonKind.NewerInput);
        plan.Single(item => item.Action == link).Reason!.Kind.Should().Be(OutOfDateReasonKind.DependencyRebuilt);
        plan.Single(item => item.Action == unrelated).WillRun.Should().BeFalse();
        graph.Actions.Should().OnlyContain(action => action.Status == ActionStatus.Pending);
        plan.Select(item => item.Action).Should().ContainInOrder(compile, link);
    }

    [Fact]
    public void Plan_Force_ReportsEveryActionAsForced()
    {
        var (graph, _) = Single(Input("a.cpp", _old), Output("a.obj", _new));

        ActionGraphPlan.Create(graph, force: true)
            .Should().OnlyContain(item => item.Reason!.Kind == OutOfDateReasonKind.Forced);
    }

    [Fact]
    public void Plan_ContentChange_NamesTheHeaderFromTheDependencyFile()
    {
        var source = Input("a.cpp", _old);
        var header = Input("Changed.h", DateTime.UtcNow);
        var unchanged = Input("same.h", _old);
        var output = Output("a.obj", _new);
        File.WriteAllText($"{output.Path}.deps.json",
            $$$"""{"Version":"1.2","Data":{"Source":"{{{Escape(source.Path)}}}","Includes":["{{{Escape(MsvcSpelling(header.Path))}}}","{{{Escape(unchanged.Path)}}}"]}}""");
        var state = new FileItem
        {
            Path = $"{output.Path}.inputs.state",
            ForceOutOfDate = true,
            IgnoreTimestamp = true,
            PendingContentState = "changed"
        };
        var graph = new ActionGraph();
        var action = Action("compile", [source, state], [output]);
        graph.AddAction(action);

        var planned = ActionGraphPlan.Create(graph).Single();

        planned.Reason!.Kind.Should().Be(OutOfDateReasonKind.ContentChanged);
        planned.Detail.Should().Be($"header changed: {header.Path}");
    }

    [Fact]
    public void Plan_ContentChangeWithoutNewerFiles_SaysTheCommandOrContentChanged()
    {
        var output = Output("a.obj", _new);
        var state = new FileItem { Path = $"{output.Path}.inputs.state", ForceOutOfDate = true, IgnoreTimestamp = true, PendingContentState = "x" };
        var graph = new ActionGraph();
        graph.AddAction(Action("compile", [Input("a.cpp", _old), state], [output]));

        ActionGraphPlan.Create(graph).Single().Detail.Should().Contain("command line");
    }

    [Fact]
    public void Involves_MatchesInputsAndSourcesIncludedByGeneratedUnityFiles()
    {
        var source = Input("Real.cpp", _old);
        var unity = Path.Combine(_root, "Intermediate", "Unity0.cpp");
        Directory.CreateDirectory(Path.GetDirectoryName(unity)!);
        File.WriteAllText(unity, $"#include \"{source.Path.Replace('\\', '/')}\"\n");
        var unityCompile = Action("compile unity", [new FileItem { Path = unity }], [Output("u.obj", _new)]);
        var direct = Action("compile direct", [source], [Output("r.obj", _new)]);
        var other = Action("compile other", [Input("Other.cpp", _old)], [Output("o.obj", _new)]);

        ActionGraphPlan.Involves(direct, source.Path).Should().BeTrue();
        ActionGraphPlan.Involves(unityCompile, source.Path).Should().BeTrue();
        ActionGraphPlan.Involves(other, source.Path).Should().BeFalse();
    }

    private (ActionGraph Graph, BuildAction Action) Single(FileItem input, FileItem output)
    {
        var graph = new ActionGraph();
        var action = Action("compile", [input], [output]);
        graph.AddAction(action);
        return (graph, action);
    }

    private static BuildAction Action(string name, IReadOnlyList<FileItem> inputs, IReadOnlyList<FileItem> outputs) => new()
    {
        Id = name,
        Type = ActionType.Compile,
        Description = name,
        CommandLine = name,
        WorkingDirectory = Path.GetTempPath(),
        Inputs = inputs,
        Outputs = outputs
    };

    private FileItem Input(string name, DateTime time) => CreateFile(name, time);

    private FileItem Output(string name, DateTime time) => CreateFile(name, time);

    private FileItem CreateFile(string name, DateTime time)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, name);
        File.SetLastWriteTimeUtc(path, time);
        return new FileItem { Path = path };
    }

    private static string Escape(string path) => path.Replace("\\", "\\\\");

    // MSVC writes dependency paths in lower case.
    private static string MsvcSpelling(string path) => OperatingSystem.IsWindows() ? path.ToLowerInvariant() : path;
}
