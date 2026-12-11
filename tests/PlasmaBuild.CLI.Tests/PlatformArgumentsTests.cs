using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.CLI.Tests;

public class PlatformArgumentsTests
{
    [Theory]
    [InlineData("Debug", BuildConfiguration.Debug)]
    [InlineData("development", BuildConfiguration.Development)]
    [InlineData(" Shipping ", BuildConfiguration.Shipping)]
    public void TryParseConfiguration_KnownName_Succeeds(string value, BuildConfiguration expected)
    {
        PlatformArguments.TryParseConfiguration(value, out var configuration, out var error).Should().BeTrue();

        configuration.Should().Be(expected);
        error.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Develop")]
    [InlineData("1")]
    [InlineData("-1")]
    [InlineData("Debug,Release")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseConfiguration_UnknownValue_ListsTheValidValues(string? value)
    {
        PlatformArguments.TryParseConfiguration(value, out _, out var error).Should().BeFalse();

        error.Should().Be($"Invalid configuration '{value}'. Valid values: Debug, Development, Release, Shipping.");
    }
}
