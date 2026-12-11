using System.CommandLine;
using System.CommandLine.Invocation;
using PlasmaBuild.CLI.Commands;

namespace PlasmaBuild.CLI.Tests;

public sealed class BuildExecutionOptionsTests
{
    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--keep-going" }, true)]
    [InlineData(new[] { "-k" }, true)]
    public void Read_KeepGoingOption_IsBoundForBuildAndRebuild(string[] arguments, bool expected)
    {
        foreach (var command in new[] { BuildCommand.Create(), RebuildCommand.Create() })
        {
            var options = Read(command, arguments);

            options.KeepGoing.Should().Be(expected);
            new BuildExecutionOptions { KeepGoing = options.KeepGoing, NoCache = true }
                .CreateExecutorOptions(Context()).KeepGoing.Should().Be(expected);
        }
    }

    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--no-cache" }, true)]
    public void Read_NoCacheOption_IsBoundForBuildAndRebuild(string[] arguments, bool expected)
    {
        foreach (var command in new[] { BuildCommand.Create(), RebuildCommand.Create() })
        {
            Read(command, arguments).NoCache.Should().Be(expected);
            command.Options.Select(option => option.Name).Should().Contain("no-cache");
        }
    }

    [Fact]
    public void CreateExecutorOptions_NoCache_DisablesBuildAndCoordinatorCaches()
    {
        var context = Context();
        var cacheDirectory = Path.Combine(context.IntermediateDirectory, "Cache");
        try
        {
            var cached = new BuildExecutionOptions { CacheDirectory = cacheDirectory }.CreateExecutorOptions(context);
            var uncached = new BuildExecutionOptions { CacheDirectory = cacheDirectory, NoCache = true }
                .CreateExecutorOptions(context);

            cached.Cache.Should().NotBeNull();
            cached.UseCoordinatorCache.Should().BeTrue();
            uncached.Cache.Should().BeNull();
            uncached.UseCoordinatorCache.Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(context.IntermediateDirectory))
                Directory.Delete(context.IntermediateDirectory, recursive: true);
        }
    }

    internal static BuildExecutionOptions Read(Command command, string[] arguments)
    {
        BuildExecutionOptions? options = null;
        var probe = new Command(command.Name);
        var binder = new BuildExecutionOptions.Binder(probe);
        probe.SetHandler(context => options = binder.Read(context));
        probe.Invoke(arguments);
        command.Options.Select(option => option.Name).Should().Contain("keep-going");
        return options!;
    }

    internal static PlasmaBuild.Core.Configuration.BuildContext Context() => new()
    {
        Platform = PlasmaBuild.Core.Configuration.TargetPlatform.Windows,
        Architecture = PlasmaBuild.Core.Configuration.TargetArchitecture.X64,
        Configuration = PlasmaBuild.Core.Configuration.BuildConfiguration.Development,
        ProjectRoot = Path.GetTempPath(),
        IntermediateDirectory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}"),
        OutputDirectory = Path.GetTempPath()
    };
}
