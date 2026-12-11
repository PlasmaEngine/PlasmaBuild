// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Generators;

namespace PlasmaBuild.Core.Tests;

public class MsBuildPreprocessorDefinitionFormatterTests
{
    [Fact]
    public void FormatDefinition_BareDefine_Unchanged()
    {
        MsBuildPreprocessorDefinitionFormatter.FormatDefinition("WIN32")
            .Should().Be("WIN32");
    }

    [Fact]
    public void FormatDefinition_NumericValue_Unchanged()
    {
        MsBuildPreprocessorDefinitionFormatter.FormatDefinition("PLASMABUILD_CONFIG_DEBUG=1")
            .Should().Be("PLASMABUILD_CONFIG_DEBUG=1");
    }

    [Fact]
    public void FormatDefinition_StringMacro_EncodesQuotesAsPercent22()
    {
        MsBuildPreprocessorDefinitionFormatter.FormatDefinition("BUILDSYSTEM_BUILDTYPE=\\\"Dev\\\"")
            .Should().Be("BUILDSYSTEM_BUILDTYPE=%22Dev%22");
    }

    [Fact]
    public void FormatDefinition_AlreadyNormalizedQuotes_EncodesPercent22()
    {
        MsBuildPreprocessorDefinitionFormatter.FormatDefinition("BUILDSYSTEM_BUILDTYPE=\"Shipping\"")
            .Should().Be("BUILDSYSTEM_BUILDTYPE=%22Shipping%22");
    }

    [Fact]
    public void FormatDefinition_MsBuildInheritanceToken_Unchanged()
    {
        MsBuildPreprocessorDefinitionFormatter.FormatDefinition("%(PreprocessorDefinitions)")
            .Should().Be("%(PreprocessorDefinitions)");
    }

    [Fact]
    public void FormatDefinitions_JoinsWithSemicolon()
    {
        var result = MsBuildPreprocessorDefinitionFormatter.FormatDefinitions(
        [
            "WIN32",
            "BUILDSYSTEM_BUILDTYPE=\\\"Dev\\\"",
            "%(PreprocessorDefinitions)"
        ]);

        result.Should().Be("WIN32;BUILDSYSTEM_BUILDTYPE=%22Dev%22;%(PreprocessorDefinitions)");
    }
}
