// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Json;

namespace PlasmaBuild.Core.Tests;

public class TargetPlatformTests
{
    [Fact]
    public void Equality_IsCaseInsensitive()
    {
        TargetPlatform.FromName("windows").Should().Be(TargetPlatform.Windows);
        (TargetPlatform.FromName("LINUX") == TargetPlatform.Linux).Should().BeTrue();
        TargetPlatform.FromName("windows").GetHashCode().Should().Be(TargetPlatform.Windows.GetHashCode());
    }

    [Fact]
    public void FromName_RegisteredPlatform_UsesCanonicalName()
    {
        TargetPlatform.FromName("ios").Name.Should().Be("iOS");
    }

    [Fact]
    public void Default_IsUnknown()
    {
        default(TargetPlatform).Should().Be(TargetPlatform.Unknown);
        default(TargetPlatform).Name.Should().Be("Unknown");
    }

    [Theory]
    [InlineData("Windows", true)]
    [InlineData("android", true)]
    [InlineData(" Linux ", true)]
    [InlineData("1", false)]
    [InlineData("Unknown", false)]
    [InlineData("NotARegisteredPlatform", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TryParse_AcceptsOnlyRegisteredPlatforms(string? value, bool expected)
    {
        TargetPlatform.TryParse(value, out var platform).Should().Be(expected);
        if (!expected)
        {
            platform.Should().Be(TargetPlatform.Unknown);
        }
    }

    [Theory]
    [InlineData("SP1")]
    [InlineData("SamplePlatform2")]
    [InlineData("My_Platform")]
    public void FromName_AllowsUnregisteredIdentifiers(string name)
    {
        TargetPlatform.FromName(name).Name.Should().Be(name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2Fast")]
    [InlineData("Has Space")]
    [InlineData("Dash-Name")]
    public void FromName_RejectsInvalidIdentifiers(string name)
    {
        var act = () => TargetPlatform.FromName(name);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Json_RoundTripsAsName()
    {
        var json = JsonSerializer.Serialize(new { Platform = TargetPlatform.Android });
        json.Should().Be("{\"Platform\":\"Android\"}");

        var platform = JsonSerializer.Deserialize<TargetPlatform>("\"windows\"");
        platform.Should().Be(TargetPlatform.Windows);
    }
}
