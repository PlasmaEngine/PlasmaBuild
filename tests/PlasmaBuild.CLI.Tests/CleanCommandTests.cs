using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.CLI.Tests;

public sealed class CleanCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCleanTests-{Guid.NewGuid():N}");

    public CleanCommandTests()
    {
        foreach (var buildRoot in new[] { "Intermediate", "Binaries" })
        {
            foreach (var folder in new[] { "Windows_Development", "Windows_Development_Monolithic", "Windows_Debug", "Linux_Development", "Notes_Misc" })
            {
                Directory.CreateDirectory(Path.Combine(_root, buildRoot, folder));
            }
        }

        Directory.CreateDirectory(Path.Combine(_root, "Intermediate", "RuleCache"));
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void FindOutputFolders_MatchesPlatformConfigurationAndMonolithicFolders()
    {
        var binaries = Path.Combine(_root, "Binaries");

        Names(CleanCommand.FindOutputFolders(binaries, null, null, null))
            .Should().BeEquivalentTo("Windows_Development", "Windows_Development_Monolithic", "Windows_Debug", "Linux_Development");
        Names(CleanCommand.FindOutputFolders(binaries, "windows", "development", null))
            .Should().BeEquivalentTo("Windows_Development", "Windows_Development_Monolithic");
        Names(CleanCommand.FindOutputFolders(binaries, "Windows", "Development", monolithic: false))
            .Should().Equal("Windows_Development");
        Names(CleanCommand.FindOutputFolders(binaries, null, null, monolithic: true))
            .Should().Equal("Windows_Development_Monolithic");
    }

    [Fact]
    public void FindOutputFolders_PlatformAndConfiguration_IncludesEveryArchitectureFolder()
    {
        var binaries = Path.Combine(_root, "Binaries");
        Directory.CreateDirectory(Path.Combine(binaries, "Windows_ARM64_Development"));
        Directory.CreateDirectory(Path.Combine(binaries, "Windows_ARM64_Development_Monolithic"));

        Names(CleanCommand.FindOutputFolders(binaries, "Windows", "Development", null)).Should().BeEquivalentTo(
            "Windows_Development", "Windows_Development_Monolithic", "Windows_ARM64_Development", "Windows_ARM64_Development_Monolithic");
        Names(CleanCommand.FindOutputFolders(binaries, "Windows", "Development", monolithic: false))
            .Should().BeEquivalentTo("Windows_Development", "Windows_ARM64_Development");
        Names(CleanCommand.FindOutputFolders(binaries, "Windows", "Development", monolithic: false, TargetArchitecture.ARM64))
            .Should().Equal("Windows_ARM64_Development");
        Names(CleanCommand.FindOutputFolders(binaries, "Windows", "Development", monolithic: false, TargetArchitecture.X64))
            .Should().Equal("Windows_Development");
    }

    [Theory]
    [InlineData("Windows_Debug", "X64", "Debug", false)]
    [InlineData("Windows_Shipping_Monolithic", "X64", "Shipping", true)]
    [InlineData("Windows_ARM64_Debug", "ARM64", "Debug", false)]
    [InlineData("Windows_ARM64_Shipping_Monolithic", "ARM64", "Shipping", true)]
    public void TryParseOutputFolder_ReadsPlatformArchitectureConfigurationAndLinkType(
        string folder, string architecture, string configuration, bool monolithic)
    {
        CleanCommand.TryParseOutputFolder(folder, out var parsedPlatform, out var parsedArchitecture, out var parsedConfiguration, out var parsedMonolithic)
            .Should().BeTrue();

        parsedPlatform.Should().Be(TargetPlatform.Windows);
        parsedArchitecture.ToString().Should().Be(architecture);
        parsedConfiguration.ToString().Should().Be(configuration);
        parsedMonolithic.Should().Be(monolithic);
    }

    [Theory]
    [InlineData("RuleCache")]
    [InlineData("Notes_Misc")]
    [InlineData("Windows_Fast")]
    [InlineData("Windows_Fast_Debug")]
    [InlineData("Windows_1_Debug")]
    public void TryParseOutputFolder_OtherFolders_AreNotOutputFolders(string folder)
    {
        CleanCommand.TryParseOutputFolder(folder, out _, out _, out _, out _).Should().BeFalse();
    }

    [Fact]
    public void CleanFolders_Platform_CleansOnlyThatPlatformIncludingMonolithicFolders()
    {
        CleanCommand.CleanFolders(_root, "Windows", null, all: false, monolithic: null).Should().Be(0);

        Remaining("Binaries").Should().BeEquivalentTo("Linux_Development", "Notes_Misc");
        Remaining("Intermediate").Should().BeEquivalentTo("Linux_Development", "Notes_Misc", "RuleCache");
    }

    [Fact]
    public void CleanFolders_ModularOnly_KeepsTheMonolithicFolder()
    {
        CleanCommand.CleanFolders(_root, "Windows", "Development", all: false, monolithic: false).Should().Be(0);

        Remaining("Binaries").Should().Contain("Windows_Development_Monolithic").And.NotContain("Windows_Development");
    }

    [Fact]
    public void CleanFolders_NoFilters_CleansAllBuildOutputs()
    {
        CleanCommand.CleanFolders(_root, null, null, all: false, monolithic: null).Should().Be(0);

        Directory.Exists(Path.Combine(_root, "Intermediate")).Should().BeFalse();
        Directory.Exists(Path.Combine(_root, "Binaries")).Should().BeFalse();
    }

    [Theory]
    [InlineData(null, "Develop")]
    [InlineData(null, "1")]
    [InlineData("NotAPlatform", null)]
    public void CleanFolders_InvalidFilter_FailsWithoutDeleting(string? platform, string? configuration)
    {
        CleanCommand.CleanFolders(_root, platform, configuration, all: false, monolithic: null).Should().Be(1);

        Remaining("Binaries").Should().HaveCount(5);
    }

    [Fact]
    public void CleanFolders_UnregisteredPlatformWithOutputs_CanStillBeCleaned()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Binaries", "Retired_Development"));

        CleanCommand.CleanFolders(_root, "Retired", null, all: false, monolithic: null).Should().Be(0);

        Remaining("Binaries").Should().NotContain("Retired_Development");
    }

    [Fact]
    public void CleanFolders_LockedFile_ReturnsFailure()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // Other systems delete open files.
        }

        var locked = Path.Combine(_root, "Binaries", "Windows_Debug", "Game.exe");
        using var stream = new FileStream(locked, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        CleanCommand.CleanFolders(_root, "Windows", "Debug", all: false, monolithic: null).Should().Be(1);
    }

    [Fact]
    public async Task ExecuteTargetCleanAsync_RemovesOnlyThatTargetsOutputsInEveryMatchingFolder()
    {
        WriteTarget("Game");
        WriteTarget("Tool");
        var modular = Path.Combine(_root, "Binaries", "Windows_Development");
        var monolithic = Path.Combine(_root, "Binaries", "Windows_Development_Monolithic");
        var files = new[]
        {
            Touch(modular, "Game.exe"), Touch(modular, "Game.pdb"), Touch(monolithic, "Game.exe"),
            Touch(modular, "Tool.exe"), Touch(modular, "Shared.dll")
        };
        var gameIntermediate = Path.Combine(_root, "Intermediate", "Windows_Development", "Targets", "Game");
        var toolIntermediate = Path.Combine(_root, "Intermediate", "Windows_Development", "Targets", "Tool");
        Touch(gameIntermediate, "Main.obj");
        Touch(toolIntermediate, "Tool.obj");

        var exitCode = await CleanCommand.ExecuteTargetCleanAsync(_root, "Game", "Windows", null, CancellationToken.None);

        exitCode.Should().Be(0);
        files.Where(File.Exists).Select(Path.GetFileName).Should().BeEquivalentTo("Tool.exe", "Shared.dll");
        Directory.Exists(gameIntermediate).Should().BeFalse();
        Directory.Exists(toolIntermediate).Should().BeTrue();
        Directory.Exists(modular).Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteTargetCleanAsync_UnknownTarget_Fails()
    {
        WriteTarget("Game");
        var exe = Touch(Path.Combine(_root, "Binaries", "Windows_Development"), "Game.exe");

        var exitCode = await CleanCommand.ExecuteTargetCleanAsync(_root, "Missing", "Windows", null, CancellationToken.None);

        exitCode.Should().Be(1);
        File.Exists(exe).Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteTargetCleanAsync_InvalidConfiguration_Fails()
    {
        WriteTarget("Game");

        (await CleanCommand.ExecuteTargetCleanAsync(_root, "Game", null, "Develop", CancellationToken.None)).Should().Be(1);
    }

    private void WriteTarget(string name) => File.WriteAllText(
        Path.Combine(_root, $"{name}.target.cs"),
        $"using PlasmaBuild.Core.Configuration;\nusing PlasmaBuild.Core.Rules;\npublic class {name}Target : TargetRules {{ public {name}Target(BuildContext context) : base(context) {{ }} }}\n");

    private static string Touch(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, name);
        return path;
    }

    private IEnumerable<string> Remaining(string buildRoot) =>
        Names(Directory.GetDirectories(Path.Combine(_root, buildRoot)));

    private static IEnumerable<string> Names(IEnumerable<string> paths) => paths.Select(path => Path.GetFileName(path)!);
}
