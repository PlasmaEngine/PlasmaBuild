using PlasmaBuild.Core.Graph;
using PlasmaBuild.Executors;

namespace PlasmaBuild.CLI.Tests;

public sealed class DirectCommandLineTests : IDisposable
{
    private static readonly string Tool = OperatingSystem.IsWindows()
        ? Path.Combine(Environment.SystemDirectory, "where.exe")
        : "/bin/echo";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");

    public DirectCommandLineTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void TrySplit_QuotedToolAndResponseFile_ReturnsLiteralArguments()
    {
        var responseFile = Path.Combine(_directory, "dir with space", "a.compile.rsp");

        var split = DirectCommandLine.TrySplit($"\"{Tool}\" @\"{responseFile}\" -c", out var executable, out var arguments);

        split.Should().BeTrue();
        executable.Should().Be(Tool);
        arguments.Should().Equal($"@{responseFile}", "-c");
    }

    [Theory]
    [InlineData("> out.txt")]
    [InlineData("&& echo done")]
    [InlineData("| more")]
    [InlineData("; echo done")]
    [InlineData("*.cpp")]
    [InlineData("\"unterminated")]
    public void TrySplit_ShellSyntax_RequiresShell(string suffix)
    {
        DirectCommandLine.TrySplit($"\"{Tool}\" {suffix}", out _, out _).Should().BeFalse();
    }

    [Fact]
    public void TrySplit_RelativeOrMissingExecutable_RequiresShell()
    {
        DirectCommandLine.TrySplit("tool -c", out _, out _).Should().BeFalse();
        DirectCommandLine.TrySplit($"\"{Path.Combine(_directory, "missing-tool")}\" -c", out _, out _).Should().BeFalse();
    }

    [Fact]
    public void TrySplit_BatchFileOnWindows_RequiresShell()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var script = Path.Combine(_directory, "tool.bat");
        File.WriteAllText(script, "@echo off");

        DirectCommandLine.TrySplit($"\"{script}\" -c", out _, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(ActionType.Compile, false)]
    [InlineData(ActionType.GeneratePCH, false)]
    [InlineData(ActionType.Link, false)]
    [InlineData(ActionType.Archive, false)]
    [InlineData(ActionType.Custom, true)]
    [InlineData(ActionType.Copy, true)]
    public void CreateLaunch_ToolActionsSkipTheShell_CustomStepsKeepIt(ActionType type, bool usesShell)
    {
        var launch = ProcessRunner.CreateLaunch(Action(type, $"\"{Tool}\" -x"));

        launch.UsesShell.Should().Be(usesShell);
        if (!usesShell)
        {
            launch.FileName.Should().Be(Tool);
            launch.Arguments.Should().Equal("-x");
        }
    }

    [Fact]
    public async Task RunActionAsync_ToolPathWithShellCharacters_RunsTheToolLiterally()
    {
        // A shell would expand these characters in a double-quoted path and fail to find the tool.
        var toolDirectory = Path.Combine(_directory, OperatingSystem.IsWindows() ? "d%PATH%x" : "d$HOME`x`");
        Directory.CreateDirectory(toolDirectory);
        var tool = Path.Combine(toolDirectory, Path.GetFileName(Tool));
        if (OperatingSystem.IsWindows())
            File.Copy(Tool, tool);
        else
            File.CreateSymbolicLink(tool, Tool);
        var argument = OperatingSystem.IsWindows() ? "/Q cmd" : "literal";

        var result = await ProcessRunner.RunActionAsync(Action(ActionType.Compile, $"\"{tool}\" {argument}"));

        result.Success.Should().BeTrue(result.StandardError);
        if (!OperatingSystem.IsWindows())
            result.StandardOutput.Trim().Should().Be("literal");
    }

    private BuildAction Action(ActionType type, string commandLine) => new()
    {
        Id = type.ToString(),
        Type = type,
        Description = type.ToString(),
        CommandLine = commandLine,
        WorkingDirectory = _directory
    };
}
