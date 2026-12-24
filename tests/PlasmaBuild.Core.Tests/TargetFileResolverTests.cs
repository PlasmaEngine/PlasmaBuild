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

    [Theory]
    [InlineData("Player", "Tools.target.cs")]
    [InlineData("shadercompiler", "Tools.target.cs")]
    [InlineData("ShaderCompilerTarget", "Tools.target.cs")]
    [InlineData("Derived", "Tools.target.cs")]
    [InlineData("InHelper", "Shared.pb.cs")]
    [InlineData("Alpha", "Alpha.target.cs")]
    [InlineData(null, "Alpha.target.cs")]
    [InlineData("Missing", null)]
    [InlineData("Missing.target.cs", null)]
    [InlineData("Commented", null)]
    [InlineData("SharedBase", null)]
    [InlineData("ToolOptions", null)]
    [InlineData("ToolModule", null)]
    [InlineData("*", null)]
    [InlineData("Alph?", null)]
    public void ResolveTargetFile_FindsTheFileThatDeclaresTheTargetClass(string? target, string? expectedFile)
    {
        var tempDir = Directory.CreateTempSubdirectory("plasmabuild-target-test-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "Alpha.target.cs"), "public class AlphaTarget : TargetRules { }");
            File.WriteAllText(Path.Combine(tempDir, "Tools.target.cs"), """
                namespace Rules;
                public class PlayerTarget : PlasmaBuild.Core.Rules.TargetRules { }
                public class ShaderCompilerTarget : TargetRules { }
                public class DerivedTarget : SharedBaseTarget { }
                // public class CommentedTarget : TargetRules { }
                public class ToolOptions { }
                """);
            File.WriteAllText(Path.Combine(tempDir, "Shared.pb.cs"),
                "public abstract class SharedBaseTarget : TargetRules { }\npublic class InHelperTarget : SharedBaseTarget { }");
            File.WriteAllText(Path.Combine(tempDir, "Tool.module.cs"), "public class ToolModule : ModuleRules { }");

            var found = TargetFileResolver.ResolveTargetFile(target, tempDir);

            found.Should().Be(expectedFile == null ? null : Path.Combine(tempDir, expectedFile));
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
