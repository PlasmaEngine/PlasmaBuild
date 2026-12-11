// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

public class CommandBuilderTests
{
    private static readonly CompileRequest Compile = new()
    {
        SourceFile = "Source/App/Main.cpp",
        OutputFile = "Intermediate/App/Main.cpp.obj",
        Configuration = BuildConfiguration.Debug,
        IncludePaths = ["Source/App"],
        Definitions = ["APP=1"],
        AdditionalFlags = ["/module-flag"]
    };

    [Fact]
    public void Msvc_Compile_ProducesExpectedArgumentsInOrder()
    {
        var arguments = new MsvcCommandBuilder().BuildCompileArguments(Compile, "Main.cpp.obj.deps.json");

        arguments.Should().Equal(
            "/nologo",
            "/c",
            "/Fo\"Intermediate/App/Main.cpp.obj\"",
            "\"Source/App/Main.cpp\"",
            "/sourceDependencies \"Main.cpp.obj.deps.json\"",
            "/std:c++20",
            "/Od",
            "/Zi",
            "/Fd\"Intermediate/App/Main.cpp.pdb\"",
            "/W4",
            "/GR",
            "/EHsc",
            "/MDd",
            "/I\"Source/App\"",
            "/DAPP=1",
            "/module-flag");
    }

    [Fact]
    public void Msvc_PlatformSettings_AreInsertedBeforeModuleSettings()
    {
        var builder = new MsvcCommandBuilder();
        builder.PlatformDefinitions.Add("_SAMPLE_PLATFORM");
        builder.PlatformCompilerFlags.Add("/arch:AVX2");
        builder.PlatformLibraries.Add("sampleplatform.lib");
        builder.PlatformLinkerFlags.Add("/NODEFAULTLIB:kernel32.lib");

        var compile = builder.BuildCompileArguments(Compile, "deps.json").ToList();
        compile.IndexOf("/D_SAMPLE_PLATFORM").Should().BeLessThan(compile.IndexOf("/DAPP=1"));
        compile.IndexOf("/arch:AVX2").Should().BeLessThan(compile.IndexOf("/module-flag"));

        var link = builder.BuildLinkArguments(new LinkRequest
        {
            ObjectFiles = ["Main.obj"],
            OutputFile = "Binaries/App.exe",
            OutputType = TargetType.Executable,
            Configuration = BuildConfiguration.Debug,
            SystemLibraries = ["user32"],
            AdditionalFlags = ["/module-link-flag"]
        }).ToList();

        link.Should().ContainInOrder("user32.lib", "sampleplatform.lib", "/NODEFAULTLIB:kernel32.lib", "/module-link-flag");
    }

    [Fact]
    public void Msvc_Archive_UsesLibStyleArguments()
    {
        var arguments = new MsvcCommandBuilder().BuildArchiveArguments(new ArchiveRequest
        {
            ObjectFiles = ["A.obj", "B.obj"],
            OutputFile = "Binaries/Core.lib"
        });

        arguments.Should().Equal("/nologo", "/OUT:\"Binaries/Core.lib\"", "\"A.obj\"", "\"B.obj\"");
    }

    [Fact]
    public void Msvc_DependencyFile_UsesSourceDependenciesJson()
    {
        var builder = new MsvcCommandBuilder();
        builder.DependencyFormat.Should().Be(CompilerDependencyFormat.MsvcJson);
        builder.GetDependencyFilePath("Main.obj").Should().Be("Main.obj.deps.json");
    }

    [Fact]
    public void Clang_Compile_AddsTargetSysrootAndPic()
    {
        var builder = new ClangCommandBuilder
        {
            TargetTriple = "aarch64-linux-android21",
            Sysroot = "/ndk/sysroot",
            PositionIndependentCode = true
        };

        var arguments = builder.BuildCompileArguments(new CompileRequest
        {
            SourceFile = "Main.cpp",
            OutputFile = "Main.o",
            Configuration = BuildConfiguration.Debug
        }, "Main.o.d");

        arguments[0].Should().Be("--target=aarch64-linux-android21");
        arguments[1].Should().Be("--sysroot=\"/ndk/sysroot\"");
        arguments.Should().Contain("-fPIC");
        arguments.Should().Contain("-MF \"Main.o.d\"");
    }

    [Fact]
    public void Clang_PrecompiledHeader_CreateAndUse()
    {
        var builder = new ClangCommandBuilder();

        var create = builder.BuildCompileArguments(new CompileRequest
        {
            SourceFile = "Pch.h",
            OutputFile = "Pch.pch",
            Configuration = BuildConfiguration.Debug,
            CreatePrecompiledHeader = true
        }, "Pch.pch.d").ToList();
        create.IndexOf("-x c++-header").Should().BeLessThan(create.IndexOf("\"Pch.h\""));

        var use = builder.BuildCompileArguments(new CompileRequest
        {
            SourceFile = "Main.cpp",
            OutputFile = "Main.o",
            Configuration = BuildConfiguration.Debug,
            PrecompiledHeader = "Pch.pch"
        }, "Main.o.d");
        use.Should().Contain("-include-pch \"Pch.pch\"");
    }

    [Fact]
    public void Clang_Link_PassesLibraryPathsThroughAndNamesAsDashL()
    {
        var arguments = new ClangCommandBuilder().BuildLinkArguments(new LinkRequest
        {
            ObjectFiles = ["Main.o"],
            OutputFile = "App",
            OutputType = TargetType.Executable,
            Configuration = BuildConfiguration.Debug,
            Libraries = ["ThirdParty/lib/libfoo.a", "/abs/libbar.so", "pthread"],
            SystemLibraries = ["m"]
        });

        arguments.Should().Contain("\"ThirdParty/lib/libfoo.a\"");
        arguments.Should().Contain("\"/abs/libbar.so\"");
        arguments.Should().Contain("-lpthread");
        arguments.Should().Contain("-lm");
    }

    [Fact]
    public void Clang_CSource_CompilesAsCWithCStandard()
    {
        var arguments = new ClangCommandBuilder().BuildCompileArguments(new CompileRequest
        {
            SourceFile = "Legacy.c",
            OutputFile = "Legacy.c.o",
            Configuration = BuildConfiguration.Debug
        }, "Legacy.c.o.d").ToList();

        arguments.IndexOf("-x c").Should().BeLessThan(arguments.IndexOf("\"Legacy.c\""));
        arguments.Should().Contain("-std=c17").And.NotContain("-std=c++20");
    }

    [Fact]
    public void Clang_ExplicitLanguageFeatures_AddsEnableFlagsOnlyWhenRequested()
    {
        var request = new CompileRequest
        {
            SourceFile = "Main.cpp",
            OutputFile = "Main.o",
            Configuration = BuildConfiguration.Debug,
            EnableRTTI = true,
            EnableExceptions = true
        };

        new ClangCommandBuilder().BuildCompileArguments(request, "Main.o.d")
            .Should().NotContain("-frtti").And.NotContain("-fexceptions");
        new ClangCommandBuilder { ExplicitlyEnableLanguageFeatures = true }.BuildCompileArguments(request, "Main.o.d")
            .Should().Contain("-frtti").And.Contain("-fexceptions");
    }

    [Fact]
    public void ResponseFileFormatter_GnuQuoting_EscapesBackslashes()
    {
        ResponseFileFormatter.Format(@"-o ""C:\Out\App.o""", ResponseFileQuoting.Gnu)
            .Should().Be(@"-o ""C:\\Out\\App.o""");
        ResponseFileFormatter.Format(@"-o ""C:\Out\App.o""", ResponseFileQuoting.Windows)
            .Should().Be(@"-o ""C:\Out\App.o""");
        new MsvcCommandBuilder().As<IToolCommandBuilder>().ResponseFileQuoting.Should().Be(ResponseFileQuoting.Windows);
    }

    [Theory]
    [InlineData(@"-DBUILDTYPE=\""Dev\""", @"-DBUILDTYPE=\""Dev\""")]       // escaped literal quotes stay escaped
    [InlineData(@"-I""C:\Dir\\""", @"-I""C:\\Dir\\""")]                    // even run before a quote: backslashes, then delimiter
    [InlineData(@"-DPATH=\\\""C:\Dir\\\""", @"-DPATH=\\\""C:\\Dir\\\""")]  // odd run before a quote: backslash and literal quote
    public void ResponseFileFormatter_GnuQuoting_KeepsWindowsEscapedQuotes(string windows, string gnu)
    {
        ResponseFileFormatter.Format(windows, ResponseFileQuoting.Gnu).Should().Be(gnu);
    }

    [Fact]
    public void Clang_Archive_UsesArStyleArguments()
    {
        var arguments = new ClangCommandBuilder().BuildArchiveArguments(new ArchiveRequest
        {
            ObjectFiles = ["A.o"],
            OutputFile = "libCore.a"
        });

        arguments.Should().Equal("rcs", "\"libCore.a\"", "\"A.o\"");
    }
}
