using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.CLI.Tests;

public class CommandLineTests
{
    [Fact]
    public void CliInvocationResolver_QuotesConfiguredExecutablePath()
    {
        var command = CliInvocationResolver.Resolve(
            overrideCommand: @"C:\Program Files\PlasmaBuild\plasmabuild.exe");

        command.Should().Be("\"C:\\Program Files\\PlasmaBuild\\plasmabuild.exe\"");
    }

    [Fact]
    public void CliInvocationResolver_UsesGeneratedMsBuildCommandByDefault()
    {
        var command = CliInvocationResolver.Resolve();

        command.Should().Be("$(PlasmaBuildCommand)");
    }

    [Fact]
    public void SynchronousProgress_ReportsBeforeReturning()
    {
        var messages = new List<string>();
        var progress = new SynchronousProgress<string>(messages.Add);

        progress.Report("Compile Source/Main.cpp");

        messages.Should().Equal("Compile Source/Main.cpp");
    }

    [Fact]
    public async Task Help_ReturnsSuccess()
    {
        var exitCode = await Program.Main(["--help"]);

        exitCode.Should().Be(0);
    }

    [Fact]
    public async Task CompileCommands_RejectsTargetAndWorkspaceTogether()
    {
        var exitCode = await Program.Main(
            ["generate", "compile-commands", "--target", "Game", "--workspace", "Engine"]);

        exitCode.Should().Be(1);
    }

    [Fact]
    public async Task CompileCommands_RejectsInvalidPlatform()
    {
        var exitCode = await Program.Main(
            ["generate", "compile-commands", "--platform", "NotAPlatform"]);

        exitCode.Should().Be(1);
    }

    [Fact]
    public void GenerateProject_PrefersWorkspaceWhenOneExists()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCliTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);

        try
        {
            File.WriteAllText(Path.Combine(directory, "Engine.workspace.cs"), "// workspace");

            GenerateCommand.ShouldPreferWorkspace(targetName: null, directory).Should().BeTrue();
            GenerateCommand.ShouldPreferWorkspace("Game", directory).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("vs2022", "Linux", "Windows")]
    [InlineData("vs2026", "Mac", "Windows")]
    [InlineData("xcode", "Windows", "Mac")]
    [InlineData("cmake", "Linux", "Linux")]
    [InlineData("rider", "Mac", "Mac")]
    [InlineData("vscode", "Linux", "Linux")]
    [InlineData("vscode", "Windows", "Windows")]
    public void GenerationPlatform_IsTheHostExceptForVisualStudioAndXcode(string ide, string host, string expected)
    {
        GenerateCommand.GetGenerationPlatform(ide, TargetPlatform.FromName(host)).ToString().Should().Be(expected);
    }

    [Theory]
    [InlineData("vs2022", TargetArchitecture.ARM64, TargetArchitecture.X64)]
    [InlineData("xcode", TargetArchitecture.ARM64, TargetArchitecture.ARM64)]
    [InlineData("xcode", TargetArchitecture.X64, TargetArchitecture.X64)]
    [InlineData("cmake", TargetArchitecture.ARM64, TargetArchitecture.ARM64)]
    [InlineData("vscode", TargetArchitecture.X86, TargetArchitecture.X64)]
    public void GenerationArchitecture_IsTheHostExceptForVisualStudio(string ide, TargetArchitecture host, TargetArchitecture expected)
    {
        GenerateCommand.GetGenerationArchitecture(ide, host).Should().Be(expected);
    }

    [Fact]
    public void IdeGenerators_IncludeEveryGeneratorTheCommandAccepts()
    {
        GenerateCommand.IdeGenerators.Should().BeEquivalentTo("vs2019", "vs2022", "vs2026", "vscode", "rider", "cmake", "xcode");
    }

    [Fact]
    public async Task AgentStart_ReportsExperimentalCapabilityAsUnavailable()
    {
        var exitCode = await Program.Main(["agent", "start"]);

        exitCode.Should().Be(1);
    }

    [Fact]
    public async Task DistributedBuild_ReportsExperimentalCapabilityAsUnavailable()
    {
        var exitCode = await Program.Main(["build", "--distribute"]);

        exitCode.Should().Be(1);
    }

    [Fact]
    public async Task CreateProject_CreatesDiscoverableWorkspaceTargetAndModule()
    {
        var parent = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCreateTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(parent);

        try
        {
            var exitCode = await Program.Main(
                ["create", "project", "Sample", "--path", parent, "--template", "console", "--json"]);

            exitCode.Should().Be(0);
            File.Exists(Path.Combine(parent, "Sample", "Sample.workspace.cs")).Should().BeTrue();
            File.Exists(Path.Combine(parent, "Sample", "Sample.target.cs")).Should().BeTrue();
            File.Exists(Path.Combine(parent, "Sample", "Source", "Sample", "Sample.module.cs")).Should().BeTrue();
            File.ReadAllText(Path.Combine(parent, "Sample", "Sample.target.cs"))
                .Should().Contain("ExtraModules.Add(\"SampleModule\")").And.Contain("TargetPlatform.Mac");
            File.ReadAllText(Path.Combine(parent, "Sample", "Source", "Sample", "Private", "Sample.cpp"))
                .Should().Contain("int main()");
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }
}
