using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace PlasmaBuild.VisualStudio.Tests;

public sealed class LauncherProjectMetadataReaderTests
{
    [Fact]
    public void ReadConditionalProperty_SearchesEveryMatchingPropertyGroup()
    {
        var document = XDocument.Parse("""
            <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup Condition="'$(Configuration)|$(Platform)'=='Development|x64'" Label="Configuration">
                <ConfigurationType>Makefile</ConfigurationType>
              </PropertyGroup>
              <PropertyGroup Condition="'$(Configuration)|$(Platform)'=='Development|x64'">
                <NMakeOutput>$(SolutionDir)Binaries\Windows_Development\PlasmaEditor.exe</NMakeOutput>
                <PlasmaBuildOutput>$(SolutionDir)Binaries\Windows_Development\PlasmaEditor.exe</PlasmaBuildOutput>
              </PropertyGroup>
            </Project>
            """);

        var output = LauncherProjectMetadataReader.ReadConditionalProperty(
            document.Root!,
            "Development",
            "x64",
            "PlasmaBuildOutput");

        output.Should().Be("$(SolutionDir)Binaries\\Windows_Development\\PlasmaEditor.exe");
    }
}
