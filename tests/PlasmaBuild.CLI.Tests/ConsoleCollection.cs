namespace PlasmaBuild.CLI.Tests;

/// <summary>
/// Tests that replace the process-wide console, console writers or environment variables run alone.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleCollection
{
    public const string Name = "Console";
}

/// <summary>
/// Captures <see cref="Console.Out"/> and Spectre's console for the duration of a test.
/// </summary>
internal sealed class CapturedConsole : IDisposable
{
    private readonly TextWriter _originalOut = Console.Out;
    private readonly Spectre.Console.IAnsiConsole _originalConsole = Spectre.Console.AnsiConsole.Console;
    private readonly StringWriter _writer = new() { NewLine = "\n" };

    public CapturedConsole()
    {
        Console.SetOut(_writer);
        Spectre.Console.AnsiConsole.Console = CliOutput.CreateConsole(noColor: true, redirected: true, _writer);
    }

    public string Text => _writer.ToString();

    public IReadOnlyList<string> Lines => Text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToList();

    public void Dispose()
    {
        Console.SetOut(_originalOut);
        Spectre.Console.AnsiConsole.Console = _originalConsole;
    }
}
