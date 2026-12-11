// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Platforms.Unix;

namespace PlasmaBuild.Core.Tests;

public class UnixCommandBuilderTests
{
    private static CompileRequest CreateRequest(string? pch = null) => new()
    {
        SourceFile = "/src/a.cpp",
        OutputFile = "/obj/a.o",
        Configuration = BuildConfiguration.Development,
        PrecompiledHeader = pch,
        PrecompiledHeaderInclude = pch == null ? null : "/src/PCH.h"
    };

    [Fact]
    public void Gcc_CompileOmitsClangOnlyFlags()
    {
        var builder = new UnixCommandBuilder { IsGcc = true, TargetTriple = "x86_64-unknown-linux-gnu", PositionIndependentCode = true };

        var args = builder.BuildCompileArguments(CreateRequest("/obj/PCH.h.gch"), "/obj/a.o.d");

        args.Should().NotContain(a => a.StartsWith("--target"));
        args.Should().NotContain(a => a.StartsWith("-include-pch"));
        args.Should().Contain("-Winvalid-pch -include \"PCH.h\"");
        args.Should().Contain($"-I\"{Path.GetDirectoryName("/obj/PCH.h.gch")}\"");
        args.Should().Contain("-fPIC");
    }

    [Fact]
    public void PrecompiledHeaderFileName_IsAGchForGccAndAPchForClang()
    {
        new UnixCommandBuilder { IsGcc = true }.GetPrecompiledHeaderFileName("/src/PCH.h").Should().Be("PCH.h.gch");
        new UnixCommandBuilder().GetPrecompiledHeaderFileName("/src/PCH.h").Should().Be("PCH.pch");
    }

    [Fact]
    public void Gcc_CreatingThePrecompiledHeader_DoesNotSearchItsOwnFolder()
    {
        var builder = new UnixCommandBuilder { IsGcc = true };
        var request = new CompileRequest
        {
            SourceFile = "/src/PCH.h",
            OutputFile = "/obj/PCH.h.gch",
            Configuration = BuildConfiguration.Development,
            CreatePrecompiledHeader = true
        };

        var args = builder.BuildCompileArguments(request, "/obj/PCH.h.gch.d");

        args.Should().NotContain(a => a.StartsWith("-I", StringComparison.Ordinal));
        args.Should().NotContain(a => a.Contains("-include", StringComparison.Ordinal));
    }

    [Fact]
    public void Clang_CompileUsesTargetAndPch()
    {
        var builder = new UnixCommandBuilder { TargetTriple = "aarch64-unknown-linux-gnu" };

        var args = builder.BuildCompileArguments(CreateRequest("/obj/PCH.pch"), "/obj/a.o.d");

        args.Should().Contain("--target=aarch64-unknown-linux-gnu");
        args.Should().Contain("-include-pch \"/obj/PCH.pch\"");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Link_UsesLldOnlyWhenAvailable(bool useLld, bool expected)
    {
        var builder = new UnixCommandBuilder { UseLld = useLld };

        var args = builder.BuildLinkArguments(new LinkRequest
        {
            OutputFile = "/bin/app",
            OutputType = TargetType.Executable,
            Configuration = BuildConfiguration.Development,
            ObjectFiles = ["/obj/a.o"]
        });

        args.Contains("-fuse-ld=lld").Should().Be(expected);
        args.Should().Contain("-pthread");
    }
}
