using System.CommandLine;
using System.CommandLine.Builder;
using System.CommandLine.Parsing;
using Spectre.Console;

namespace PlasmaBuild.CLI.Tests;

[Collection(ConsoleCollection.Name)]
public sealed class CliOutputTests : IDisposable
{
    private readonly string _sdkRoot = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"PlasmaBuildCliOutputTests-{Guid.NewGuid():N}")).FullName;

    public void Dispose()
    {
        Directory.Delete(_sdkRoot, recursive: true);
    }

    [Fact]
    public void CreateConsole_NoColorAndRedirected_WritesPlainUnwrappedText()
    {
        var writer = new StringWriter();
        var console = CliOutput.CreateConsole(noColor: true, redirected: true, writer);
        var longPath = new string('x', 300);

        console.MarkupLine($"[red]Error:[/] {longPath}");

        writer.ToString().TrimEnd().Should().Be($"Error: {longPath}");
        console.Profile.Width.Should().Be(CliOutput.RedirectedWidth);
    }

    [Fact]
    public async Task Middleware_SetsVerbosityAndSdkRootForTheCommandAndRestoresThem()
    {
        var previous = Environment.GetEnvironmentVariable(CliOutput.SdkRootEnvironmentVariable);
        OutputVerbosity? seenVerbosity = null;
        string? seenSdkRoot = null;
        using var console = new CapturedConsole();

        var exitCode = await Invoke(["--verbose", "--sdk-root", _sdkRoot], () =>
        {
            seenVerbosity = CliOutput.Verbosity;
            seenSdkRoot = Environment.GetEnvironmentVariable(CliOutput.SdkRootEnvironmentVariable);
        });

        exitCode.Should().Be(0);
        seenVerbosity.Should().Be(OutputVerbosity.Verbose);
        seenSdkRoot.Should().Be(_sdkRoot);
        CliOutput.Verbosity.Should().Be(OutputVerbosity.Normal);
        Environment.GetEnvironmentVariable(CliOutput.SdkRootEnvironmentVariable).Should().Be(previous);
    }

    [Fact]
    public async Task Middleware_Quiet_SetsQuietVerbosity()
    {
        OutputVerbosity? seen = null;
        using var console = new CapturedConsole();

        (await Invoke(["-q"], () => seen = CliOutput.Verbosity)).Should().Be(0);

        seen.Should().Be(OutputVerbosity.Quiet);
    }

    [Fact]
    public async Task Middleware_NoColor_RemovesAnsiSequences()
    {
        using var console = new CapturedConsole();
        var original = AnsiConsole.Console;
        var supportsAnsi = true;

        await Invoke(["--no-color"], () => supportsAnsi = AnsiConsole.Profile.Capabilities.Ansi);

        supportsAnsi.Should().BeFalse();
        AnsiConsole.Console.Should().BeSameAs(original);
    }

    [Theory]
    [InlineData("--verbose", "--quiet")]
    [InlineData("--sdk-root", "Z:/definitely/missing/sdk")]
    public async Task Middleware_InvalidGlobalOptions_FailWithoutRunningTheCommand(string first, string second)
    {
        var ran = false;
        using var console = new CapturedConsole();

        var exitCode = await Invoke([first, second], () => ran = true);

        exitCode.Should().Be(1);
        ran.Should().BeFalse();
        console.Text.Should().StartWith("Error:");
    }

    private static Task<int> Invoke(string[] args, Action handler)
    {
        var verbose = new Option<bool>(["--verbose", "-v"]);
        var quiet = new Option<bool>(["--quiet", "-q"]);
        var noColor = new Option<bool>("--no-color");
        var sdkRoot = CliOutput.CreateSdkRootOption();
        var root = new RootCommand();
        root.AddGlobalOption(verbose);
        root.AddGlobalOption(quiet);
        root.AddGlobalOption(noColor);
        root.AddGlobalOption(sdkRoot);
        root.SetHandler(handler);
        return new CommandLineBuilder(root)
            .AddMiddleware(CliOutput.CreateMiddleware(verbose, quiet, noColor, sdkRoot))
            .Build()
            .InvokeAsync(args);
    }
}
