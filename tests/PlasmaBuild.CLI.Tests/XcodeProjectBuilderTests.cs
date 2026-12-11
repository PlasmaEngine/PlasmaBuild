using PlasmaBuild.CLI.Commands;

namespace PlasmaBuild.CLI.Tests;

public class XcodeProjectBuilderTests
{
    [Fact]
    public void CreateIndexSettings_TakesIncludePathsAndDefinitionsOfEverySource()
    {
        var settings = XcodeProjectBuilder.CreateIndexSettings(
        [
            Command("/src/Bridge.mm", "-I/src/Public", "-DSHARED=1", "-DOBJC_ONLY=1", "-std=c++20"),
            Command("/src/Main.cpp", "-I/src/Public", "-isystem", "/sdk/include", "-D", "SHARED=1", "-DCPP_ONLY=1", "-std=c++20")
        ]);

        settings.IncludePaths.Should().Equal("/src/Public", "/sdk/include");
        settings.Definitions.Should().Equal("SHARED=1", "OBJC_ONLY=1", "CPP_ONLY=1");
    }

    [Fact]
    public void CreateIndexSettings_KeepsOnlyFlagsEverySourceIsCompiledWith()
    {
        var settings = XcodeProjectBuilder.CreateIndexSettings(
        [
            Command("/src/Bridge.mm", "-fno-exceptions", "-include", "/src/Prefix.h", "-fobjc-weak"),
            Command("/src/Main.cpp", "-fno-exceptions", "-include", "/src/Prefix.h", "-fno-rtti"),
            Command("/src/Other.cpp", "-fno-exceptions", "-include", "/src/Other.h")
        ]);

        settings.OtherFlags.Should().Equal("-fno-exceptions");
    }

    [Fact]
    public void CreateIndexSettings_KeepsAFlagAndItsValueTogether()
    {
        var settings = XcodeProjectBuilder.CreateIndexSettings(
        [
            Command("/src/Main.cpp", "-include", "/src/Prefix.h", "-Wall"),
            Command("/src/Other.cpp", "-Wall", "-include", "/src/Prefix.h")
        ]);

        settings.OtherFlags.Should().Equal("-include", "/src/Prefix.h", "-Wall");
    }

    [Fact]
    public void CreateIndexSettings_TakesEachLanguageStandardFromItsOwnSources()
    {
        var settings = XcodeProjectBuilder.CreateIndexSettings(
        [
            Command("/src/Platform.m", "-std=gnu11"),
            Command("/src/Bridge.mm", "-std=gnu++17"),
            Command("/src/Codec.c", "-std=c17"),
            Command("/src/Main.cpp", "-std=c++20")
        ]);

        settings.CppStandard.Should().Be("c++20");
        settings.CStandard.Should().Be("c17");
    }

    [Fact]
    public void CreateIndexSettings_FallsBackToObjectiveCStandards()
    {
        var settings = XcodeProjectBuilder.CreateIndexSettings(
        [
            Command("/src/Platform.m", "-std=gnu11"),
            Command("/src/Bridge.mm", "-std=gnu++17")
        ]);

        settings.CppStandard.Should().Be("gnu++17");
        settings.CStandard.Should().Be("gnu11");
    }

    [Fact]
    public void CreateIndexSettings_IgnoresOutputsOptimisationAndTheSourceItself()
    {
        var settings = XcodeProjectBuilder.CreateIndexSettings(
        [
            Command("/src/Main.cpp", "-c", "/src/Main.cpp", "-o", "/obj/Main.o", "-O2", "-MMD", "-MF", "/obj/Main.d", "--target=arm64-apple-macos13", "-Wextra")
        ]);

        settings.OtherFlags.Should().Equal("-Wextra");
        settings.IncludePaths.Should().BeEmpty();
    }

    [Fact]
    public void CreateIndexSettings_NoCommands_ReturnsEmptySettings()
    {
        var settings = XcodeProjectBuilder.CreateIndexSettings([]);

        settings.IncludePaths.Should().BeEmpty();
        settings.OtherFlags.Should().BeEmpty();
        settings.CppStandard.Should().BeNull();
    }

    private static (string SourceFile, IReadOnlyList<string> Arguments) Command(string source, params string[] arguments) =>
        (source, ["clang++", .. arguments, "-c", source]);
}
