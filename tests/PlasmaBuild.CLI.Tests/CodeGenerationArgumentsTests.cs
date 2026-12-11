// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.CLI.Tests;

public class CodeGenerationArgumentsTests
{
    [Fact]
    public void TryParse_CombinesRepeatedAndCommaSeparatedSanitizers()
    {
        CodeGenerationArguments.TryParse(["address", "undefined"], false, null, false, out var repeated, out _).Should().BeTrue();
        CodeGenerationArguments.TryParse(["address,undefined"], false, null, false, out var separated, out _).Should().BeTrue();

        repeated.Sanitizers.Should().Be(Sanitizers.Address | Sanitizers.Undefined);
        separated.Should().Be(repeated);
    }

    [Theory]
    [InlineData("generate", ProfileGuidedOptimization.Generate, null)]
    [InlineData("generate=Profiles", ProfileGuidedOptimization.Generate, "Profiles")]
    [InlineData("use=Profiles/App.profdata", ProfileGuidedOptimization.Use, "Profiles/App.profdata")]
    public void TryParse_ReadsTheProfileStageAndPath(string value, ProfileGuidedOptimization stage, string? path)
    {
        CodeGenerationArguments.TryParse([], true, value, false, out var settings, out var error).Should().BeTrue(error);

        settings.ProfileGuidedOptimization.Should().Be(stage);
        settings.ProfilePath.Should().Be(path);
        settings.LinkTimeOptimization.Should().BeTrue();
    }

    [Theory]
    [InlineData(new[] { "memory" }, null, false, "Unknown sanitizer 'memory'")]
    [InlineData(new[] { "address", "thread" }, null, false, "address and thread")]
    [InlineData(new string[0], "use", false, "--pgo use=<path>")]
    [InlineData(new string[0], "train", false, "Unknown --pgo value")]
    [InlineData(new string[0], "generate", true, "cannot be combined")]
    public void TryParse_RejectsInvalidValuesAndCombinations(string[] sanitize, string? pgo, bool coverage, string expected)
    {
        CodeGenerationArguments.TryParse(sanitize, false, pgo, coverage, out var settings, out var error).Should().BeFalse();

        error.Should().Contain(expected);
        settings.Should().Be(CodeGenerationSettings.Default);
    }

    [Theory]
    [InlineData("build")]
    [InlineData("rebuild")]
    public async Task BuildCommands_RejectInvalidCombinationsBeforeBuilding(string command)
    {
        var exitCode = await Program.Main([command, "--sanitize", "address,thread"]);

        exitCode.Should().NotBe(0);
    }
}
