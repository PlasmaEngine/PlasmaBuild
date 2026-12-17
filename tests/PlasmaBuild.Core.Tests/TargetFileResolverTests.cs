// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Tests;

public class TargetFileResolverTests
{
    [Fact]
    public void SelectTarget_ByName_MatchesTargetRulesName()
    {
        var context = CreateContext();
        var targets = new TargetRules[]
        {
            new AlphaTarget(context),
            new BetaTarget(context)
        };

        var selected = TargetFileResolver.SelectTarget(targets, "Alpha", null);

        selected.Should().NotBeNull();
        selected!.Name.Should().Be("Alpha");
    }

    [Fact]
    public void SelectTarget_ByFileName_MatchesTypeName()
    {
        var context = CreateContext();
        var targets = new TargetRules[]
        {
            new AlphaTarget(context),
            new BetaTarget(context)
        };

        var selected = TargetFileResolver.SelectTarget(targets, null, "BetaTarget.target.cs");

        selected.Should().NotBeNull();
        selected!.Name.Should().Be("Beta");
    }

    [Fact]
    public void SelectTarget_UnknownName_ReturnsNull()
    {
        var context = CreateContext();
        var targets = new TargetRules[]
        {
            new AlphaTarget(context),
            new BetaTarget(context)
        };

        var selected = TargetFileResolver.SelectTarget(targets, "DoesNotExist", null);

        selected.Should().BeNull();
    }

    [Fact]
    public void ResolveTargetFile_UnknownTargetName_ReturnsNullInsteadOfDefault()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "plasmabuild-target-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var alphaFile = Path.Combine(tempDir, "Alpha.target.cs");
            File.WriteAllText(alphaFile, "// target");

            TargetFileResolver.ResolveTargetFile("DoesNotExist", tempDir).Should().BeNull();
            TargetFileResolver.ResolveTargetFile("Alpha,Beta", tempDir).Should().BeNull();
            TargetFileResolver.ResolveTargetFile("Alpha", tempDir).Should().Be(alphaFile);
            TargetFileResolver.ResolveTargetFile(null, tempDir).Should().Be(alphaFile);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static BuildContext CreateContext() => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = "/test",
        OutputDirectory = "/test/bin",
        IntermediateDirectory = "/test/obj"
    };

    private sealed class AlphaTarget : TargetRules
    {
        public AlphaTarget(BuildContext context) : base(context) { }
    }

    private sealed class BetaTarget : TargetRules
    {
        public BetaTarget(BuildContext context) : base(context) { }
    }
}
