using System.CommandLine;
using System.CommandLine.Parsing;
using PlasmaBuild.CLI.Commands;

namespace PlasmaBuild.CLI.Tests;

public class CommandOptionTests
{
    private static readonly string[] GlobalAliases = ["--verbose", "-v", "--quiet", "-q", "--no-color", "--sdk-root"];

    // A short alias means the same thing in every command that has it.
    private static readonly Dictionary<string, string[]> ShortAliasMeanings = new()
    {
        ["-p"] = ["--platform", "--path"],
        ["-c"] = ["--configuration"],
        ["-a"] = ["--arch"],
        ["-d"] = ["--device"]
    };

    [Fact]
    public void Options_HaveUniqueAliasesThatKeepOneMeaningAcrossCommands()
    {
        foreach (var command in AllCommands())
        {
            var aliases = command.Options.SelectMany(option => option.Aliases.Select(alias => (Alias: alias, Option: option))).ToList();

            aliases.Select(entry => entry.Alias).Concat(GlobalAliases)
                .Should().OnlyHaveUniqueItems($"options of '{command.Name}' must not clash with each other or with global options");
            foreach (var (alias, option) in aliases.Where(entry => ShortAliasMeanings.ContainsKey(entry.Alias)))
            {
                ShortAliasMeanings[alias].Should().Contain(
                    option.Aliases.First(name => name.StartsWith("--", StringComparison.Ordinal)),
                    $"'{alias}' of '{command.Name}' must keep its meaning");
            }
        }
    }

    [Fact]
    public void Build_AcceptsTheFlagsToolsDependOn()
    {
        var parse = BuildCommand.Create().Parse(
            ["Game", "-p", "Windows", "-a", "x64", "-c", "Debug", "--jobs", "4", "--result-json", "r.json", "--trace", "t.json", "--dry-run"]);

        parse.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Rebuild_AcceptsTheBuildLayoutOptions()
    {
        var parse = RebuildCommand.Create().Parse(
            ["Game", "-c", "Debug", "--monolithic", "--no-unity", "--sequential-targets", "--result-json", "r.json", "--trace", "t.json"]);

        parse.Errors.Should().BeEmpty();
    }

    private static IEnumerable<Command> AllCommands()
    {
        Command[] roots =
        [
            BuildCommand.Create(), RebuildCommand.Create(), CleanCommand.Create(), DeployCommand.Create(),
            DeployCommand.CreateRun(), GenerateCommand.Create(), AgentCommand.Create(), CoordinatorCommand.Create(),
            InfoCommand.Create(), InspectCommand.Create(), ExplainCommand.Create(), CreateCommand.Create(),
            PlatformsCommand.Create()
        ];
        var pending = new Stack<Command>(roots);
        while (pending.Count > 0)
        {
            var command = pending.Pop();
            yield return command;
            foreach (var subcommand in command.Subcommands)
            {
                pending.Push(subcommand);
            }
        }
    }
}
