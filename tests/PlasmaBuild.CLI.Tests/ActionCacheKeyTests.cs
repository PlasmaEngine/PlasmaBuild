using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Executors.Caching;

namespace PlasmaBuild.CLI.Tests;

public sealed class ActionCacheKeyTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildKeyTests-{Guid.NewGuid():N}");
    private readonly Sha256DigestCalculator _calculator = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void Compute_SameProjectInTwoDirectories_ProducesTheSameKey()
    {
        var first = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "first"));
        var second = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "second", "nested"));

        Key(first.Root, first.CreateCompile()).Should().Be(Key(second.Root, second.CreateCompile()));
    }

    [Fact]
    public void Compute_ToolContentChanged_ChangesTheKey()
    {
        var checkout = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "first"));
        var before = Key(checkout.Root, checkout.CreateCompile());

        File.WriteAllText(checkout.Tool, "compiler v2");

        Key(checkout.Root, checkout.CreateCompile()).Should().NotBe(before);
    }

    [Fact]
    public void Compute_IgnoresSyntheticStateInputs()
    {
        var checkout = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "first"));
        var before = Key(checkout.Root, checkout.CreateCompile());

        File.WriteAllText($"{checkout.Object}.inputs.state", $"absolute {checkout.Root}");

        Key(checkout.Root, checkout.CreateCompile()).Should().Be(before);
    }

    [Fact]
    public void Compute_MissingInputOrTool_HasNoKey()
    {
        var checkout = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "first"));
        File.Delete(checkout.Source);
        var missingInput = Key(checkout.Root, checkout.CreateCompile());
        var missingTool = Key(checkout.Root, new BuildAction
        {
            Id = "shell", Type = ActionType.Compile, Description = "shell", CommandLine = "echo hello",
            WorkingDirectory = checkout.Root, Outputs = [new FileItem { Path = checkout.Object }]
        });

        missingInput.Should().BeNull();
        missingTool.Should().BeNull();
    }

    [Theory]
    [InlineData(ActionType.Compile, true, true)]
    [InlineData(ActionType.Link, true, true)]
    [InlineData(ActionType.Compile, false, false)]
    [InlineData(ActionType.Custom, true, false)]
    [InlineData(ActionType.Copy, true, false)]
    public void IsCacheable_OnlyToolActionsWithOutputs(ActionType type, bool hasOutputs, bool expected)
    {
        var action = new BuildAction
        {
            Id = "action", Type = type, Description = "action", CommandLine = "tool", WorkingDirectory = _directory,
            Outputs = hasOutputs ? [new FileItem { Path = "out" }] : []
        };

        ActionCacheKey.IsCacheable(action).Should().Be(expected);
    }

    [Fact]
    public void CachePaths_WritesPathsUnderTheRootRelativeAndRestoresThemAgainstAnotherRoot()
    {
        var first = new CachePaths(Path.Combine(_directory, "first"));
        var second = new CachePaths(Path.Combine(_directory, "second"));
        var outside = Path.Combine(Path.GetTempPath(), "outside.h");

        var key = first.ToKey(Path.Combine(_directory, "first", "Source", "Main.cpp"));

        key.Should().Be("Source/Main.cpp");
        second.FromKey(key).Should().Be(Path.Combine(_directory, "second", "Source", "Main.cpp"));
        first.FromKey(first.ToKey(outside)).Should().Be(outside);
        first.ToKey(Path.Combine(_directory, "first2", "x.h")).Should().NotStartWith("first2");
    }

    [Fact]
    public void CachePaths_ReplaceRoot_ReplacesWholePathComponentsOnly()
    {
        var root = Path.Combine(_directory, "game");
        var paths = new CachePaths(root);

        var replaced = paths.ReplaceRoot($"/I\"{root}{Path.DirectorySeparatorChar}Source\" /Fo{root}2{Path.DirectorySeparatorChar}a.obj {root}");

        replaced.Should().Be(
            $"/I\"{CachePaths.RootToken}{Path.DirectorySeparatorChar}Source\" /Fo{root}2{Path.DirectorySeparatorChar}a.obj {CachePaths.RootToken}");
    }

    private string? Key(string root, BuildAction action) =>
        ActionCacheKey.Compute(action, new CachePaths(root), new FileDigestCache(_calculator), _calculator)?.ToString();
}
