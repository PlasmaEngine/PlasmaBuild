// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Platforms.Unix;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Choosing the Linux and FreeBSD host compiler from CXX, CC and AR, and from what is installed.
/// </summary>
public sealed class HostCompilerSelectionTests
{
    private static readonly string[] Defaults = ["clang++-18", "clang++", "g++"];

    private static HostCompiler? Select(
        IReadOnlyDictionary<string, string> environment,
        IReadOnlyDictionary<string, string> installed,
        Func<string, string?>? versionLine = null) =>
        HostCompilerSelection.Select(
            name => environment.GetValueOrDefault(name),
            name => installed.GetValueOrDefault(name),
            versionLine ?? (path => path.Contains("clang", StringComparison.Ordinal) ? "clang version 18.1.3" : "g++ (GCC) 13.2.0"),
            Defaults);

    [Fact]
    public void Select_WithoutEnvironment_PicksTheFirstInstalledDefault()
    {
        var compiler = Select(
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["clang++"] = "/usr/bin/clang++", ["g++"] = "/usr/bin/g++", ["llvm-ar"] = "/usr/bin/llvm-ar" });

        compiler.Should().Be(new HostCompiler("/usr/bin/clang++", IsClang: true, "18.1.3", "/usr/bin/llvm-ar"));
    }

    [Fact]
    public void Select_NothingInstalledAndNothingNamed_ReturnsNull()
    {
        Select(new Dictionary<string, string>(), new Dictionary<string, string>()).Should().BeNull();
    }

    [Fact]
    public void Select_Cxx_WinsOverDetectionAndCc()
    {
        var compiler = Select(
            new Dictionary<string, string> { ["CXX"] = "g++-13", ["CC"] = "clang" },
            new Dictionary<string, string> { ["clang++"] = "/usr/bin/clang++", ["g++-13"] = "/usr/bin/g++-13", ["gcc-ar-13"] = "/usr/bin/gcc-ar-13" });

        compiler!.CompilerPath.Should().Be("/usr/bin/g++-13");
        compiler.IsClang.Should().BeFalse();
        compiler.Version.Should().Be("13.2.0");
        compiler.ArchiverPath.Should().Be("/usr/bin/gcc-ar-13", "GCC archives of LTO objects need the plugin gcc-ar loads");
    }

    [Fact]
    public void Select_CcOnly_UsesItsCxxDriver()
    {
        var compiler = Select(
            new Dictionary<string, string> { ["CC"] = "/opt/llvm/bin/clang-19" },
            new Dictionary<string, string> { ["/opt/llvm/bin/clang++-19"] = "/opt/llvm/bin/clang++-19" });

        compiler!.CompilerPath.Should().Be("/opt/llvm/bin/clang++-19");
        compiler.IsClang.Should().BeTrue();
    }

    [Fact]
    public void Select_CompilerNamedButMissing_IsStillUsedSoTheBuildReportsIt()
    {
        var compiler = Select(
            new Dictionary<string, string> { ["CXX"] = "g++-99" },
            new Dictionary<string, string> { ["clang++"] = "/usr/bin/clang++" },
            _ => null);

        compiler!.CompilerPath.Should().Be("g++-99");
        compiler.IsClang.Should().BeFalse();
        compiler.Version.Should().BeNull();
        compiler.ArchiverPath.Should().Be("ar");
    }

    [Fact]
    public void Select_LauncherAndOptionsInCxx_AreDropped()
    {
        var compiler = Select(
            new Dictionary<string, string> { ["CXX"] = "ccache clang++ -stdlib=libc++" },
            new Dictionary<string, string> { ["clang++"] = "/usr/bin/clang++" });

        compiler!.CompilerPath.Should().Be("/usr/bin/clang++");
    }

    [Fact]
    public void Select_Ar_OverridesTheArchiver()
    {
        var compiler = Select(
            new Dictionary<string, string> { ["AR"] = "/opt/tools/ar" },
            new Dictionary<string, string> { ["g++"] = "/usr/bin/g++", ["gcc-ar"] = "/usr/bin/gcc-ar" });

        compiler!.ArchiverPath.Should().Be("/opt/tools/ar");
    }

    [Fact]
    public void Select_GenericDriverThatIsClang_IsDetectedFromItsBanner()
    {
        var compiler = Select(
            new Dictionary<string, string> { ["CXX"] = "c++" },
            new Dictionary<string, string> { ["c++"] = "/usr/bin/c++" },
            _ => "FreeBSD clang version 18.1.6 (https://github.com/llvm/llvm-project.git llvmorg-18.1.6-0-g1118c2e05e67)");

        compiler!.IsClang.Should().BeTrue();
        compiler.Version.Should().Be("18.1.6");
    }

    [Theory]
    [InlineData("clang", "clang++")]
    [InlineData("clang-18", "clang++-18")]
    [InlineData("gcc", "g++")]
    [InlineData("gcc-13", "g++-13")]
    [InlineData("/usr/bin/x86_64-linux-gnu-gcc-12", "/usr/bin/x86_64-linux-gnu-g++-12")]
    [InlineData("cc", "c++")]
    [InlineData("/usr/local/bin/cc", "/usr/local/bin/c++")]
    [InlineData("clang++", "clang++")]
    [InlineData("icx", "icx")]
    public void GetCxxDriver_MapsCDriversToTheirCxxCounterparts(string cCompiler, string expected)
    {
        HostCompilerSelection.GetCxxDriver(cCompiler).Should().Be(expected);
    }

    [Theory]
    [InlineData("/usr/bin/g++-13", false, new[] { "gcc-ar-13", "gcc-ar", "ar" })]
    [InlineData("/usr/bin/aarch64-linux-gnu-g++", false, new[] { "aarch64-linux-gnu-gcc-ar", "aarch64-linux-gnu-ar", "gcc-ar", "ar" })]
    [InlineData("/usr/bin/clang++-18", true, new[] { "llvm-ar-18", "llvm-ar", "ar" })]
    public void GetArchiverCandidates_PreferTheArchiverMatchingTheCompiler(string compiler, bool isClang, string[] expected)
    {
        HostCompilerSelection.GetArchiverCandidates(compiler, isClang).Should().Equal(expected);
    }

    [Theory]
    [InlineData("Clang", false)]
    [InlineData("GCC", true)]
    public void ClangToolchain_DetectedFamily_WinsOverTheCompilerName(string family, bool expectGcc)
    {
        var sdk = new SDKInfo
        {
            Version = "1",
            InstallPath = "/usr/bin",
            AdditionalPaths = new Dictionary<string, string>
            {
                ["ClangPath"] = "/usr/bin/c++",
                [ClangToolchain.CompilerFamilyKey] = family
            }
        };

        var toolchain = new ClangToolchain(sdk, TargetPlatform.Linux, TargetArchitecture.X64);

        toolchain.CommandBuilder.Should().BeOfType<UnixCommandBuilder>().Which.IsGcc.Should().Be(expectGcc);
        toolchain.Name.Should().Be(expectGcc ? "GCC" : "Clang");
    }
}
