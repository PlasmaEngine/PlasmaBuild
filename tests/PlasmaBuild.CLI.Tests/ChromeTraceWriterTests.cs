using System.Text.Json;
using PlasmaBuild.CLI.Reporting;
using PlasmaBuild.Core.Graph;

namespace PlasmaBuild.CLI.Tests;

public class ChromeTraceWriterTests
{
    [Fact]
    public void Write_ProducesCompleteEventsPerTargetAndWorker()
    {
        var compile = Action("Game:action_1", ActionType.Compile, "Compile Main.cpp", "Main.cpp", "Main.obj");
        var link = Action("Game:action_2", ActionType.Link, "Link Game.exe", "Main.obj", "Game.exe");
        var trace = new ChromeTrace(
            DateTimeOffset.Parse("2026-01-02T03:04:05Z"),
            [(1, "Core"), (2, "Game")],
            [new TracedTarget("Game", 2, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(30), "succeeded")],
            [
                new TracedAction(compile, 2, 1, TimeSpan.FromMilliseconds(2), TimeSpan.FromMilliseconds(12.5), Result(compile, exitCode: 0)),
                new TracedAction(link, 2, 2, TimeSpan.FromMilliseconds(13), TimeSpan.FromMilliseconds(29), Result(link, exitCode: 0))
            ]);

        using var document = Write(trace);
        var root = document.RootElement;
        root.GetProperty("displayTimeUnit").GetString().Should().Be("ms");
        var events = root.GetProperty("traceEvents").EnumerateArray().ToList();

        events.Should().Contain(e => Is(e, "M", "process_name") && e.GetProperty("pid").GetInt32() == 1 &&
            e.GetProperty("args").GetProperty("name").GetString() == "Core");
        events.Should().Contain(e => Is(e, "M", "thread_name") && e.GetProperty("pid").GetInt32() == 2 &&
            e.GetProperty("tid").GetInt32() == 2 && e.GetProperty("args").GetProperty("name").GetString() == "Worker 2");

        var compileEvent = events.Single(e => Is(e, "X", "Compile Main.cpp"));
        compileEvent.GetProperty("ts").GetInt64().Should().Be(2000);
        compileEvent.GetProperty("dur").GetInt64().Should().Be(10500);
        compileEvent.GetProperty("pid").GetInt32().Should().Be(2);
        compileEvent.GetProperty("tid").GetInt32().Should().Be(1);
        compileEvent.GetProperty("cat").GetString().Should().Be("Compile");
        var args = compileEvent.GetProperty("args");
        args.GetProperty("id").GetString().Should().Be("Game:action_1");
        args.GetProperty("input").GetString().Should().Be("Main.cpp");
        args.GetProperty("outputs").EnumerateArray().Select(output => output.GetString()).Should().Equal("Main.obj");
        args.GetProperty("success").GetBoolean().Should().BeTrue();
        args.GetProperty("exitCode").GetInt32().Should().Be(0);
        args.GetProperty("command").GetString().Should().Be("cl Main.cpp");

        var targetEvent = events.Single(e => Is(e, "X", "Game") && e.GetProperty("cat").GetString() == "target");
        targetEvent.GetProperty("tid").GetInt32().Should().Be(0);
        targetEvent.GetProperty("dur").GetInt64().Should().Be(29000);
        targetEvent.GetProperty("args").GetProperty("status").GetString().Should().Be("succeeded");
    }

    [Fact]
    public void Write_ToFile_IsValidJson()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTrace-{Guid.NewGuid():N}.json");
        try
        {
            ChromeTraceWriter.Write(path, new ChromeTrace(DateTimeOffset.Now, [], [], []));

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            document.RootElement.GetProperty("traceEvents").GetArrayLength().Should().Be(0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static bool Is(JsonElement traceEvent, string phase, string name) =>
        traceEvent.GetProperty("ph").GetString() == phase && traceEvent.GetProperty("name").GetString() == name;

    private static JsonDocument Write(ChromeTrace trace)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            ChromeTraceWriter.WriteDocument(writer, trace);
        }

        return JsonDocument.Parse(stream.ToArray());
    }

    private static BuildAction Action(string id, ActionType type, string description, string input, string output) => new()
    {
        Id = id,
        Type = type,
        Description = description,
        CommandLine = $"cl {input}",
        WorkingDirectory = ".",
        Inputs = [new FileItem { Path = input }],
        Outputs = [new FileItem { Path = output }]
    };

    private static ActionResult Result(BuildAction action, int exitCode) => new()
    {
        Action = action,
        Success = exitCode == 0,
        ExitCode = exitCode,
        Duration = TimeSpan.FromMilliseconds(10)
    };
}
