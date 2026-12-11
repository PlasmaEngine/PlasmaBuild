using System.CommandLine;
using System.Text.Json;
using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.CLI.Tests;

public class GeneratorCatalogTests
{
    private static List<JsonElement> ListGenerators(Func<GeneratorDescriptor, string?> getUnavailableReason, out JsonDocument document)
    {
        var output = new StringWriter();
        GeneratorCatalog.WriteListJson(
            output,
            GeneratorCatalog.Generators,
            getUnavailableReason,
            TargetPlatform.Linux,
            TargetArchitecture.ARM64);

        document = JsonDocument.Parse(output.ToString());
        return document.RootElement.GetProperty("generators").EnumerateArray().ToList();
    }

    private static string[] Strings(JsonElement element, string property) =>
        element.GetProperty(property).EnumerateArray().Select(value => value.GetString()!).ToArray();

    [Fact]
    public void Generators_CoverEveryIdeTheCommandAccepts()
    {
        GeneratorCatalog.Generators.Where(generator => generator.IsIde).Select(generator => generator.Id)
            .Should().BeEquivalentTo(GenerateCommand.IdeGenerators);
        GeneratorCatalog.Generators.Select(generator => generator.Id).Should().OnlyHaveUniqueItems();
        GeneratorCatalog.Generators.Should().ContainSingle(generator => generator.Id == "compile-commands" && !generator.IsIde);
    }

    [Fact]
    public void WriteListJson_DescribesWhatAnIdeGeneratorWritesAndHowToRunIt()
    {
        var generators = ListGenerators(_ => null, out var document);
        using var _ = document;

        var visualStudio = generators.Single(generator => generator.GetProperty("id").GetString() == "vs2026");
        visualStudio.GetProperty("displayName").GetString().Should().Be("Visual Studio 2026");
        visualStudio.GetProperty("kind").GetString().Should().Be("ide");
        visualStudio.GetProperty("platform").GetString().Should().Be("Windows");
        visualStudio.GetProperty("architecture").GetString().Should().Be("X64");
        visualStudio.GetProperty("available").GetBoolean().Should().BeTrue();
        visualStudio.GetProperty("unavailableReason").ValueKind.Should().Be(JsonValueKind.Null);
        visualStudio.GetProperty("openFile").GetString().Should().Be("{name}.slnx");
        visualStudio.GetProperty("statusFile").GetString().Should().Be("{name}.slnx");
        Strings(visualStudio, "outputs").Should().Equal("{name}.slnx", "Intermediate/ProjectFiles/");
        Strings(visualStudio, "workspaceArguments").Should().Equal("generate", "workspace", "--ide", "vs2026", "--workspace", "{name}");
        Strings(visualStudio, "targetArguments").Should().Equal("generate", "project", "--ide", "vs2026", "--target", "{name}");

        // Generators that describe the build of the machine they run on report the host.
        var cmake = generators.Single(generator => generator.GetProperty("id").GetString() == "cmake");
        cmake.GetProperty("platform").GetString().Should().Be("Linux");
        cmake.GetProperty("architecture").GetString().Should().Be("ARM64");

        // VS Code keeps the workspace file it created, so another file tells how old the generated files are.
        var code = generators.Single(generator => generator.GetProperty("id").GetString() == "vscode");
        code.GetProperty("openFile").GetString().Should().Be("{name}.code-workspace");
        code.GetProperty("statusFile").GetString().Should().Be(".vscode/tasks.json");
    }

    [Fact]
    public void WriteListJson_DescribesTheCompilationDatabaseWithTheSelectionItTakes()
    {
        var generators = ListGenerators(_ => null, out var document);
        using var _ = document;

        var database = generators.Single(generator => generator.GetProperty("id").GetString() == "compile-commands");
        database.GetProperty("kind").GetString().Should().Be("compilationDatabase");
        database.GetProperty("platform").ValueKind.Should().Be(JsonValueKind.Null);
        database.GetProperty("openFile").GetString().Should().Be("compile_commands.json");
        Strings(database, "workspaceArguments").Should().Equal(
            "generate", "compile-commands", "--workspace", "{name}", "--platform", "{platform}",
            "--configuration", "{configuration}", "--arch", "{arch}", "--output", "compile_commands.json");
        Strings(database, "targetArguments").Should().Contain(["--target", "{name}"]).And.NotContain("--workspace");
    }

    [Fact]
    public void WriteListJson_KeepsUnavailableGeneratorsAndSaysWhy()
    {
        var generators = ListGenerators(
            generator => generator.Id == "xcode" ? "Needs macOS." : null,
            out var document);
        using var _ = document;

        generators.Should().HaveCount(GeneratorCatalog.Generators.Count);
        var xcode = generators.Single(generator => generator.GetProperty("id").GetString() == "xcode");
        xcode.GetProperty("available").GetBoolean().Should().BeFalse();
        xcode.GetProperty("unavailableReason").GetString().Should().Be("Needs macOS.");
        xcode.GetProperty("platform").GetString().Should().Be("Mac");
        generators.Where(generator => generator.GetProperty("id").GetString() != "xcode")
            .Should().OnlyContain(generator => generator.GetProperty("available").GetBoolean());
    }

    [Fact]
    public void UnavailableReason_IsOnlyGivenForGeneratorsThisMachineCannotRun()
    {
        foreach (var generator in GeneratorCatalog.Generators.Where(generator => generator.Id != "xcode"))
        {
            GeneratorCatalog.GetUnavailableReason(generator).Should().BeNull();
        }

        if (!OperatingSystem.IsMacOS())
        {
            GeneratorCatalog.GetUnavailableReason(GeneratorCatalog.Generators.Single(generator => generator.Id == "xcode"))
                .Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Arguments_ParseWithTheGenerateCommand()
    {
        var root = new RootCommand { GenerateCommand.Create() };

        foreach (var generator in GeneratorCatalog.Generators)
        {
            foreach (var workspace in new[] { true, false })
            {
                var arguments = generator.GetArguments(workspace)
                    .Select(argument => argument
                        .Replace("{name}", "Game")
                        .Replace("{platform}", "Windows")
                        .Replace("{arch}", "X64")
                        .Replace("{configuration}", "Development"))
                    .ToArray();

                root.Parse(arguments).Errors.Should().BeEmpty($"'{string.Join(' ', arguments)}' is what tools run");
            }
        }
    }

    [Fact]
    public void GenerateList_IsASubcommandWithAJsonOption()
    {
        var root = new RootCommand { GenerateCommand.Create() };

        root.Parse("generate", "list", "--json").Errors.Should().BeEmpty();
        root.Parse("generate", "list").Errors.Should().BeEmpty();
    }
}
