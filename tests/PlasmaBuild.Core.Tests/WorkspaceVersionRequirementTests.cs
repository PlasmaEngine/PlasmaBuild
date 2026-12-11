using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Tests;

public sealed class WorkspaceVersionRequirementTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildVersionTests-{Guid.NewGuid():N}");

    public WorkspaceVersionRequirementTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1")]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.beta")]
    [InlineData("1.0.0-alpha.beta", "1.0.0-beta")]
    [InlineData("1.0.0-beta", "1.0.0-beta.2")]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.11")]
    [InlineData("1.0.0-beta.11", "1.0.0-rc.1")]
    [InlineData("1.0.0-rc.1", "1.0.0")]
    [InlineData("0.1.0-preview.9", "0.1.0-preview.30")]
    [InlineData("0.1.0", "0.1.1-preview.1")]
    [InlineData("0.9.9", "0.10.0")]
    [InlineData("1.9.0", "2.0.0")]
    public void CompareTo_FollowsSemanticVersionPrecedence(string lower, string higher)
    {
        SemanticVersion.TryParse(lower, out var low).Should().BeTrue();
        SemanticVersion.TryParse(higher, out var high).Should().BeTrue();

        low.CompareTo(high).Should().BeNegative();
        high.CompareTo(low).Should().BePositive();
    }

    [Theory]
    [InlineData("1", "1.0.0")]
    [InlineData("v1.2", "1.2.0")]
    [InlineData("1.2.3+build.5", "1.2.3")]
    [InlineData("0.1.0-preview.30+abc123", "0.1.0-preview.30")]
    public void TryParse_NormalisesShortFormsAndIgnoresBuildMetadata(string text, string expected)
    {
        SemanticVersion.TryParse(text, out var version).Should().BeTrue();
        SemanticVersion.TryParse(expected, out var normalised).Should().BeTrue();

        version.Should().Be(normalised);
        version.GetHashCode().Should().Be(normalised.GetHashCode());
        version.ToString().Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.2.3.4")]
    [InlineData("1..2")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0-alpha..1")]
    [InlineData("1.0.0-al_pha")]
    [InlineData("-1.0.0")]
    public void TryParse_RejectsInvalidVersions(string text)
    {
        SemanticVersion.TryParse(text, out _).Should().BeFalse();
    }

    [Fact]
    public void EnsureSatisfied_WithoutSettingsFile_DoesNothing()
    {
        var act = () => WorkspaceVersionRequirement.EnsureSatisfied(_root, "0.0.1");

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("0.1.0-preview.30", "0.1.0-preview.30")]
    [InlineData("0.1.0-preview.30", "0.1.0")]
    [InlineData("0.1.0", "0.2.0-preview.1")]
    public void EnsureSatisfied_CurrentVersionMeetsMinimum_DoesNotThrow(string minimum, string current)
    {
        WriteSettings($$"""{ "minimumVersion": "{{minimum}}" }""");

        var act = () => WorkspaceVersionRequirement.EnsureSatisfied(_root, current);

        act.Should().NotThrow();
    }

    [Fact]
    public void EnsureSatisfied_OlderVersion_ExplainsHowToUpdate()
    {
        var settings = WriteSettings("""
            {
                // Rules use newer APIs.
                "minimumVersion": "0.1.0-preview.31",
            }
            """);
        var nested = Directory.CreateDirectory(Path.Combine(_root, "Source", "Game")).FullName;

        var act = () => WorkspaceVersionRequirement.EnsureSatisfied(nested, "0.1.0-preview.30");

        act.Should().Throw<RuleCompilationException>()
            .WithMessage($"This workspace requires PlasmaBuild 0.1.0-preview.31 or newer ({settings}), but this is PlasmaBuild 0.1.0-preview.30.*dotnet tool update*");
    }

    [Fact]
    public void ReadMinimumVersion_MissingProperty_ReturnsNull()
    {
        var settings = WriteSettings("""{ "other": 1 }""");

        WorkspaceVersionRequirement.ReadMinimumVersion(settings).Should().BeNull();
    }

    [Fact]
    public void ReadMinimumVersion_InvalidJson_ReportsFileLineAndColumn()
    {
        var settings = WriteSettings("{\n  \"minimumVersion\": \n}");

        var act = () => WorkspaceVersionRequirement.ReadMinimumVersion(settings);

        act.Should().Throw<RuleCompilationException>().WithMessage($"{settings}(3,*): error PB1012:*");
    }

    [Fact]
    public void ReadMinimumVersion_InvalidVersion_ReportsTheValue()
    {
        var settings = WriteSettings("""{ "minimumVersion": "latest" }""");

        var act = () => WorkspaceVersionRequirement.ReadMinimumVersion(settings);

        act.Should().Throw<RuleCompilationException>().WithMessage("*error PB1012: minimumVersion 'latest' is not a semantic version*");
    }

    [Fact]
    public void DescribeCompileFailure_MissingApiErrors_SuggestsDeclaringOrUpdatingTheVersion()
    {
        WorkspaceVersionRequirement.DescribeCompileFailure(_root, ["CS1061"], "0.1.0")
            .Should().Contain("PlasmaBuild 0.1.0 lacks").And.Contain(WorkspaceVersionRequirement.FileName);

        WriteSettings("""{ "minimumVersion": "0.2.0" }""");
        WorkspaceVersionRequirement.DescribeCompileFailure(_root, ["CS0246"], "0.1.0")
            .Should().Contain("requires PlasmaBuild 0.2.0 or newer; this is PlasmaBuild 0.1.0");
    }

    [Fact]
    public void DescribeCompileFailure_OtherErrors_AddsNothing()
    {
        WorkspaceVersionRequirement.DescribeCompileFailure(_root, ["CS1002"], "0.1.0").Should().BeEmpty();
    }

    [Fact]
    public async Task CompileRulesAsync_ChecksTheMinimumVersionBeforeCompiling()
    {
        WriteSettings("""{ "minimumVersion": "999.0.0" }""");
        // Rules that would not compile: the version check must report first.
        await File.WriteAllTextAsync(Path.Combine(_root, "Broken.module.cs"), "this is not C#");

        var act = () => new RuleCompiler(Path.Combine(_root, "RuleCache")).CompileRulesAsync(_root);

        await act.Should().ThrowAsync<RuleCompilationException>()
            .WithMessage("This workspace requires PlasmaBuild 999.0.0 or newer*");
    }

    [Fact]
    public async Task CompileRulesAsync_MissingApiErrors_SuggestDeclaringAMinimumVersion()
    {
        await File.WriteAllTextAsync(
            Path.Combine(_root, "Broken.module.cs"),
            "using PlasmaBuild.Core.Configuration;\nusing PlasmaBuild.Core.Rules;\npublic class BrokenModule : ModuleRules\n{\n    public BrokenModule(BuildContext context) : base(context) { NewerApi(); }\n}\n");

        var act = () => new RuleCompiler(Path.Combine(_root, "RuleCache")).CompileRulesAsync(_root);

        (await act.Should().ThrowAsync<RuleCompilationException>())
            .Which.Message.Should().Contain("may use APIs that PlasmaBuild").And.Contain("\"minimumVersion\"");
    }

    private string WriteSettings(string json)
    {
        var path = Path.Combine(_root, WorkspaceVersionRequirement.FileName);
        File.WriteAllText(path, json);
        return path;
    }
}
