using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.CLI.Tests;

public class IdeDiagnosticsTests
{
    [Theory]
    [InlineData("visualstudio", "VisualStudio")]
    [InlineData("VisualStudio", "VisualStudio")]
    [InlineData("clang", "Clang")]
    [InlineData("console", "Console")]
    [InlineData("unknown", "Console")]
    [InlineData(null, "Console")]
    public void Parse_SelectsFormat(string? value, string expected)
    {
        IdeDiagnostics.Parse(value).ToString().Should().Be(expected);
    }

    [Fact]
    public void FormatError_Clang_StartsWithErrorForXcodeIssueNavigator()
    {
        IdeDiagnostics.FormatError(DiagnosticsFormat.Clang, "PB1005", "No target found.")
            .Should().Be("error: PB1005: No target found.");
    }

    [Fact]
    public void FormatError_VisualStudio_UsesMsBuildCanonicalFormat()
    {
        IdeDiagnostics.FormatError(DiagnosticsFormat.VisualStudio, "PB1005", "No target found.")
            .Should().Be("PlasmaBuild: error PB1005: No target found.");
    }

    [Fact]
    public void WriteActionDiagnostics_Clang_WritesWarningsOfSuccessfulActionsUnprefixed()
    {
        var result = CreateResult(
            CreateActionResult("Compile Main.cpp", success: true, error: "Main.cpp:3:5: warning: unused variable 'x'"),
            CreateActionResult("Compile Other.cpp", success: false, error: "Other.cpp:7:1: error: expected ';'", exitCode: 1));
        var output = new StringWriter();
        var error = new StringWriter();

        IdeDiagnostics.WriteActionDiagnostics(DiagnosticsFormat.Clang, result, output, error);

        var lines = error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        lines.Should().Equal(
            "Main.cpp:3:5: warning: unused variable 'x'",
            "Other.cpp:7:1: error: expected ';'",
            "error: PB0001: Compile Other.cpp failed with exit code 1");
        output.ToString().Should().NotContain("stderr:");
    }

    [Fact]
    public void WriteActionDiagnostics_VisualStudio_WritesFailedActionsOnly()
    {
        var result = CreateResult(
            CreateActionResult("Compile Main.cpp", success: true, output: "Main.cpp(3): warning C4101: 'x': unreferenced local variable"),
            CreateActionResult("Compile Other.cpp", success: false, output: "Other.cpp(7): error C2143: syntax error", exitCode: 2));
        var output = new StringWriter();
        var error = new StringWriter();

        IdeDiagnostics.WriteActionDiagnostics(DiagnosticsFormat.VisualStudio, result, output, error);

        output.ToString().Should().Contain("Other.cpp(7): error C2143").And.NotContain("C4101");
        error.ToString().Trim().Should().Be("PlasmaBuild: error PB0001: Compile Other.cpp failed with exit code 2");
    }

    private static BuildResult CreateResult(params ActionResult[] actions) => new()
    {
        Success = actions.All(action => action.Success),
        TotalDuration = TimeSpan.Zero,
        TotalActions = actions.Length,
        SuccessfulActions = actions.Count(action => action.Success),
        FailedActions = actions.Count(action => !action.Success),
        SkippedActions = 0,
        CachedActions = 0,
        ActionResults = actions
    };

    private static ActionResult CreateActionResult(
        string description,
        bool success,
        string output = "",
        string error = "",
        int exitCode = 0) => new()
    {
        Action = new BuildAction
        {
            Id = description,
            Type = ActionType.Compile,
            Description = description,
            CommandLine = "compiler",
            WorkingDirectory = "."
        },
        Success = success,
        Duration = TimeSpan.Zero,
        StandardOutput = output,
        StandardError = error,
        ExitCode = exitCode
    };
}
