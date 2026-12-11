using System.CommandLine;
using System.CommandLine.Parsing;
using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI.Tests;

public sealed class HostDeployerTests : IDisposable
{
    private static readonly string ExecutableExtension = OperatingSystem.IsWindows() ? ".exe" : "";
    private static readonly string LibraryName = OperatingSystem.IsWindows() ? "Helper.dll" : OperatingSystem.IsMacOS() ? "libHelper.dylib" : "libHelper.so";
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildHostDeployTests-{Guid.NewGuid():N}");
    private readonly TargetPlatform _host = PlatformFactory.GetHostPlatform();
    private readonly BuildContext _context;
    private readonly List<string> _output = [];
    private readonly List<string> _errors = [];

    public HostDeployerTests()
    {
        _context = new BuildContext
        {
            Platform = _host,
            Architecture = TargetArchitecture.X64,
            Configuration = BuildConfiguration.Development,
            ProjectRoot = _root,
            IntermediateDirectory = Path.Combine(_root, "Intermediate", "Host_Development"),
            OutputDirectory = Path.Combine(_root, "Binaries", "Host_Development")
        };
        Directory.CreateDirectory(_context.OutputDirectory);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData(new[] { "Game", "--", "--level", "Test" }, "Game", new[] { "--level", "Test" })]
    [InlineData(new[] { "--", "--level", "Test" }, null, new[] { "--level", "Test" })]
    [InlineData(new[] { "--", "Game" }, null, new[] { "Game" })]
    [InlineData(new[] { "Game", "-c", "Debug" }, "Game", new string[0])]
    [InlineData(new[] { "-c", "Debug", "--", "-c", "x" }, null, new[] { "-c", "x" })]
    public void Run_PassesEverythingAfterTheSeparatorToTheApplication(string[] args, string? expectedTarget, string[] expectedArguments)
    {
        var command = DeployCommand.CreateRun();
        var parse = command.Parse(args);
        var target = parse.GetValueForArgument((Argument<string?>)command.Arguments[0]);
        var arguments = parse.GetValueForArgument((Argument<string[]>)command.Arguments[1]);

        var (splitTarget, splitArguments) = HostDeployOptions.SplitApplicationArguments(parse, target, arguments);

        splitTarget.Should().Be(expectedTarget);
        splitArguments.Should().Equal(expectedArguments);
    }

    [Fact]
    public void RunAndDeploy_HaveTheirHostOptions()
    {
        DeployCommand.CreateRun().Parse(["Game", "--working-directory", ".", "--monolithic"]).Errors.Should().BeEmpty();
        DeployCommand.Create().Parse(["Game", "-o", "out", "--monolithic"]).Errors.Should().BeEmpty();
        DeployCommand.Create().Parse(["Game", "--working-directory", "."]).Errors.Should().NotBeEmpty();
    }

    [Fact]
    public void TryCreate_OnlySupportsTheHostPlatform()
    {
        var other = _host == TargetPlatform.Windows ? TargetPlatform.Linux : TargetPlatform.Windows;

        HostDeployer.TryCreate(_host, null, null).Should().NotBeNull();
        HostDeployer.TryCreate(other, null, null).Should().BeNull();
    }

    [Fact]
    public void GetDeploymentFiles_CollectsTheExecutableLibrariesRuntimeTargetsAndPostBuildOutputs()
    {
        var target = new GameTarget(_context);
        target.RuntimeTargets.Add("Tool");
        target.PostBuildSteps.Add(new BuildStep
        {
            Description = "Copy data",
            Command = "copy",
            Outputs = [Path.Combine(_context.OutputDirectory, "Data", "Config.ini"), Path.Combine(_root, "Elsewhere.txt")]
        });
        var executable = Touch("Game" + ExecutableExtension);
        var library = Touch(LibraryName);
        var tool = Touch("Tool" + ExecutableExtension);
        var data = Touch(Path.Combine("Data", "Config.ini"));
        Touch("Game.pdb");
        File.WriteAllText(Path.Combine(_root, "Elsewhere.txt"), "");

        var files = HostDeployer.GetDeploymentFiles(Request(target), executable);

        files.Should().BeEquivalentTo([executable, library, tool, data]);
        files[0].Should().Be(executable);
    }

    [Fact]
    public async Task DeployAsync_WithoutOutput_AsksForOne()
    {
        var deployer = HostDeployer.TryCreate(_host, null, outputDirectory: null)!;

        (await deployer.DeployAsync(Request(new GameTarget(_context)))).Should().Be(1);

        _errors.Should().ContainSingle().Which.Should().Contain("error PB3010").And.Contain("--output");
    }

    [Fact]
    public async Task DeployAsync_CopiesTheFilesKeepingTheirLayout()
    {
        var target = new GameTarget(_context);
        target.PostBuildSteps.Add(new BuildStep
        {
            Description = "Copy data",
            Command = "copy",
            Outputs = [Path.Combine(_context.OutputDirectory, "Data", "Config.ini")]
        });
        Touch("Game" + ExecutableExtension);
        Touch(LibraryName);
        Touch(Path.Combine("Data", "Config.ini"));
        var destination = Path.Combine(_root, "Deploy");
        var deployer = HostDeployer.TryCreate(_host, null, destination)!;

        (await deployer.DeployAsync(Request(target))).Should().Be(0);

        File.Exists(Path.Combine(destination, "Game" + ExecutableExtension)).Should().BeTrue();
        File.Exists(Path.Combine(destination, LibraryName)).Should().BeTrue();
        File.Exists(Path.Combine(destination, "Data", "Config.ini")).Should().BeTrue();
        _output.Should().Contain($"Deployed 3 file(s) to {destination}");
        _errors.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_NotBuilt_SaysHowToBuild()
    {
        var deployer = HostDeployer.TryCreate(_host, null, null)!;

        (await deployer.RunAsync(Request(new GameTarget(_context)))).Should().Be(1);

        _errors.Should().ContainSingle().Which.Should().Contain("error PB3013").And.Contain("plasmabuild build Game -c Development");
    }

    [Fact]
    public async Task RunAsync_Library_IsNotAnExecutable()
    {
        var target = new GameTarget(_context) { Type = TargetType.StaticLibrary };
        var deployer = HostDeployer.TryCreate(_host, null, null)!;

        (await deployer.RunAsync(Request(target))).Should().Be(1);

        _errors.Should().ContainSingle().Which.Should().Contain("error PB3012");
    }

    [Fact]
    public async Task RunAsync_MissingWorkingDirectory_Fails()
    {
        Touch("Game" + ExecutableExtension);
        var deployer = HostDeployer.TryCreate(_host, Path.Combine(_root, "Missing"), null)!;

        (await deployer.RunAsync(Request(new GameTarget(_context)))).Should().Be(1);

        _errors.Should().ContainSingle().Which.Should().Contain("error PB3011");
    }

    [Fact]
    public void HostDeploySettings_NamesTheMonolithicAndArchitectureFolders()
    {
        new HostDeploySettings(Monolithic: true).GetOutputFolder(TargetPlatform.Windows, TargetArchitecture.X64, BuildConfiguration.Debug)
            .Should().Be("Windows_Debug_Monolithic");
        new HostDeploySettings().GetOutputFolder(TargetPlatform.Windows, TargetArchitecture.X64, BuildConfiguration.Debug)
            .Should().Be("Windows_Debug");
        new HostDeploySettings(Monolithic: true).GetOutputFolder(TargetPlatform.Windows, TargetArchitecture.ARM64, BuildConfiguration.Debug)
            .Should().Be("Windows_ARM64_Debug_Monolithic");
    }

    private PlatformDeployRequest Request(TargetRules target) => new()
    {
        Target = target,
        Context = _context,
        Output = _output.Add,
        Error = _errors.Add
    };

    private string Touch(string relativePath)
    {
        var path = Path.Combine(_context.OutputDirectory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, relativePath);
        return Path.GetFullPath(path);
    }

    private sealed class GameTarget(BuildContext context) : TargetRules(context);
}
