// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms.WebAssembly;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Compile, link and archive arguments of the Emscripten toolchain, with <c>em++ --cflags</c> answered by a fake.
/// </summary>
public sealed class EmscriptenToolchainTests : IDisposable
{
    private const string FakeCompilerFlags = "--target=wasm32-unknown-emscripten -fignore-exceptions --sysroot=/emsdk/cache/sysroot";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildEmscriptenToolchain-{Guid.NewGuid():N}");
    private readonly List<IReadOnlyList<string>> _queries = [];

    public EmscriptenToolchainTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Paths_UseClangToCompileAndEmxxToLink()
    {
        var toolchain = CreateToolchain();

        toolchain.CompilerPath.Should().Be("/emsdk/upstream/bin/clang++");
        toolchain.LinkerPath.Should().Be("/emsdk/upstream/emscripten/em++");
        toolchain.ArchiverPath.Should().Be("/emsdk/upstream/bin/llvm-ar");
        toolchain.Platform.Should().Be(TargetPlatform.WebAssembly);
        (toolchain.ObjectFileExtension, toolchain.StaticLibraryExtension, toolchain.ExecutableExtension)
            .Should().Be((".o", ".a", ".js"));
        toolchain.Assembler.Should().BeNull();
    }

    [Fact]
    public void Paths_CompileWithEmxxWhenAsked()
    {
        var toolchain = CreateToolchain(compileWithEmcc: true);

        toolchain.CompilerPath.Should().Be("/emsdk/upstream/emscripten/em++");
        toolchain.CompilesWithEmcc.Should().BeTrue();
    }

    [Theory]
    [InlineData("emcc", true)]
    [InlineData("EM++", true)]
    [InlineData("clang", false)]
    [InlineData(null, false)]
    public void UsesEmccToCompile_ReadsTheCompilerVariable(string? value, bool expected)
    {
        EmscriptenToolchain.UsesEmccToCompile(value).Should().Be(expected);
    }

    [Fact]
    public void CompileArguments_StartWithTheFlagsEmxxReports()
    {
        var arguments = Build(CreateToolchain(), Compile());

        arguments.Take(3).Should().Equal("--target=wasm32-unknown-emscripten", "-fignore-exceptions", "--sysroot=/emsdk/cache/sysroot");
        arguments.Should().Contain("-pthread").And.Contain("-msimd128").And.Contain("-fwasm-exceptions");
        arguments.Should().NotContain("--use-port=emdawnwebgpu", "clang gets the port's include folders from --cflags instead");
        _queries.Should().ContainSingle().Which.Should().Contain("--use-port=emdawnwebgpu").And.Contain("-pthread");
    }

    [Fact]
    public void CompileArguments_AskEmxxOncePerSetOfFlags()
    {
        var toolchain = CreateToolchain();

        Build(toolchain, Compile());
        Build(toolchain, Compile("/src/Other.cpp"));
        Build(toolchain, Compile(wasm: WebAssemblyCodeGeneration.Default with { Threads = false, MainOnWorker = false }));

        _queries.Should().HaveCount(2);
    }

    [Fact]
    public void CompileArguments_ThroughEmxx_PassThePortFlagThemselves()
    {
        var arguments = Build(CreateToolchain(compileWithEmcc: true), Compile());

        arguments.Should().Contain("--use-port=emdawnwebgpu");
        arguments.Should().NotContain("--target=wasm32-unknown-emscripten");
        _queries.Should().BeEmpty();
    }

    [Fact]
    public void CompileArguments_FollowTheCodeGenerationSettings()
    {
        var wasm = WebAssemblyCodeGeneration.Default with
        {
            Threads = false,
            MainOnWorker = false,
            Simd = false,
            Exceptions = WebAssemblyExceptions.JavaScript
        };

        var arguments = Build(CreateToolchain(), Compile(wasm: wasm));

        arguments.Should().NotContain("-pthread").And.NotContain("-msimd128");
        arguments.Should().Contain("-fexceptions").And.NotContain("-fwasm-exceptions");
    }

    [Fact]
    public void CompileArguments_HaveNoTargetTripleOrPic()
    {
        var arguments = Build(CreateToolchain(compileWithEmcc: true), Compile());

        arguments.Should().NotContain(argument => argument.StartsWith("--target=", StringComparison.Ordinal));
        arguments.Should().NotContain("-fPIC");
    }

    [Theory]
    [InlineData(BuildConfiguration.Debug, new[] { "-O0", "-sASSERTIONS=2", "-sSTACK_OVERFLOW_CHECK=2" }, new string[0])]
    [InlineData(BuildConfiguration.Development, new[] { "-O2", "-sASSERTIONS=1", "--profiling-funcs", "-gsource-map" }, new[] { "-g" })]
    [InlineData(BuildConfiguration.Release, new[] { "-O2", "-sASSERTIONS=0" }, new[] { "-g", "--closure=1", "-sENVIRONMENT=web,worker" })]
    [InlineData(BuildConfiguration.Shipping, new[] { "-O3", "-sASSERTIONS=0", "--closure=1", "-sENVIRONMENT=web,worker" }, new[] { "-g", "-gsource-map" })]
    public void LinkArguments_DependOnTheConfiguration(BuildConfiguration configuration, string[] expected, string[] absent)
    {
        var arguments = Builder().BuildLinkArguments(Link(configuration: configuration));

        arguments.Should().Contain(expected);
        foreach (var flag in absent) arguments.Should().NotContain(flag);
    }

    [Fact]
    public void LinkArguments_DefaultsAimAtThreadedWebGpuGames()
    {
        var arguments = Builder().BuildLinkArguments(Link());

        arguments.Should().Contain([
            "-pthread", "-msimd128", "-fwasm-exceptions",
            "-sPTHREAD_POOL_SIZE=navigator.hardwareConcurrency",
            "-sPROXY_TO_PTHREAD", "-sEXIT_RUNTIME", "-sOFFSCREENCANVAS_SUPPORT",
            "-sMALLOC=mimalloc", $"-sINITIAL_MEMORY={WebAssemblyTargetSettings.DefaultInitialMemory}",
            "-sALLOW_MEMORY_GROWTH", "-sMAXIMUM_MEMORY=4294967296", "-Wno-pthreads-mem-growth",
            "--use-port=emdawnwebgpu"
        ]);
        arguments.Should().Contain(argument => argument.StartsWith("--shell-file ", StringComparison.Ordinal));
    }

    [Fact]
    public void LinkArguments_WithTheHtmlPage_WriteTheHtmlFile()
    {
        var arguments = Builder().BuildLinkArguments(Link());

        arguments.Should().Contain("-o \"/bin/Game.html\"");
    }

    [Fact]
    public void LinkArguments_WithoutTheHtmlPage_WriteTheLoader()
    {
        var wasm = WebAssemblyCodeGeneration.Default with { HtmlShell = false };

        var arguments = Builder().BuildLinkArguments(Link(wasm: wasm));

        arguments.Should().Contain("-o \"/bin/Game.js\"");
        arguments.Should().NotContain(argument => argument.StartsWith("--shell-file", StringComparison.Ordinal));
    }

    [Fact]
    public void LinkArguments_PassFilesExportsAndJavaScript()
    {
        var wasm = WebAssemblyCodeGeneration.Default with
        {
            WebGpu = false,
            WebGL = WebGLVersion.WebGL2,
            ThreadPoolSize = 4,
            StackSize = 1048576,
            PreloadFiles = [new WebAssemblyFile("/game/Content", null)],
            EmbedFiles = [new WebAssemblyFile("/game/config.ini", "/config.ini")],
            ExportedFunctions = ["tick"],
            ExportedRuntimeMethods = ["ccall", "cwrap"],
            ExtraLinkerFlags = ["-sVERBOSE"]
        };
        var inputs = new WebAssemblyLinkInputs
        {
            JsLibraries = ["/src/library.js"],
            PreJs = ["/src/pre.js"],
            PostJs = ["/src/post.js"],
            ExportedFunctions = ["_resize", "tick"]
        };

        var arguments = Builder().BuildLinkArguments(Link(wasm: wasm, inputs: inputs));

        arguments.Should().Contain([
            "-sPTHREAD_POOL_SIZE=4", "-sSTACK_SIZE=1048576",
            "-sMIN_WEBGL_VERSION=2", "-sMAX_WEBGL_VERSION=2",
            "--preload-file \"/game/Content@/Content\"",
            "--embed-file \"/game/config.ini@/config.ini\"",
            "-sEXPORTED_FUNCTIONS=_main,_tick,_resize",
            "-sEXPORTED_RUNTIME_METHODS=ccall,cwrap",
            "--js-library \"/src/library.js\"", "--pre-js \"/src/pre.js\"", "--post-js \"/src/post.js\""
        ]);
        arguments[^1].Should().Be("-sVERBOSE", "extra flags come last so they can override");
        arguments.Should().NotContain("--use-port=emdawnwebgpu");
    }

    [Fact]
    public void LinkArguments_Modularize_ExportsAnEsModule()
    {
        var wasm = WebAssemblyCodeGeneration.Default with { HtmlShell = false, Modularize = true, ExportName = "createGame" };

        Builder().BuildLinkArguments(Link(wasm: wasm))
            .Should().Contain(["-sMODULARIZE", "-sEXPORT_ES6", "-sEXPORT_NAME=createGame"]);
    }

    [Theory]
    [InlineData(WebAssemblyAllocator.DlMalloc, "-sMALLOC=dlmalloc")]
    [InlineData(WebAssemblyAllocator.EmMalloc, "-sMALLOC=emmalloc")]
    public void LinkArguments_UseTheChosenAllocator(WebAssemblyAllocator allocator, string flag)
    {
        var wasm = WebAssemblyCodeGeneration.Default with { Allocator = allocator };

        Builder().BuildLinkArguments(Link(wasm: wasm)).Should().Contain(flag);
    }

    [Fact]
    public void LinkArguments_OnTheMainThread_CanUseJspi()
    {
        var wasm = WebAssemblyCodeGeneration.Default with { MainOnWorker = false, Async = WebAssemblyAsync.Jspi };

        var arguments = Builder().BuildLinkArguments(Link(wasm: wasm));

        arguments.Should().Contain("-sJSPI").And.NotContain("-sPROXY_TO_PTHREAD");
    }

    [Fact]
    public void LinkSideOutputs_ListEverythingEmscriptenMayWrite()
    {
        var wasm = WebAssemblyCodeGeneration.Default with { PreloadFiles = [new WebAssemblyFile("/game/Content", null)] };

        var outputs = Builder().GetLinkSideOutputs(Link(wasm: wasm));

        outputs.Should().BeEquivalentTo(
            "/bin/Game.wasm", "/bin/Game.wasm.map", "/bin/Game.symbols", "/bin/Game.html", "/bin/Game.data", "/bin/Game.worker.js");
    }

    [Fact]
    public void LinkInputFiles_IncludeTheShellScriptsAndPackagedFiles()
    {
        var wasm = WebAssemblyCodeGeneration.Default with
        {
            ShellFile = "/game/shell.html",
            PreloadFiles = [new WebAssemblyFile("/game/Content", null)],
            EmbedFiles = [new WebAssemblyFile("/game/config.ini", null)]
        };
        var inputs = new WebAssemblyLinkInputs { JsLibraries = ["/src/library.js"], PreJs = ["/src/pre.js"], PostJs = ["/src/post.js"] };

        var files = Builder().GetLinkInputFiles(Link(wasm: wasm, inputs: inputs));

        files.Should().BeEquivalentTo(
            "/game/shell.html", "/src/library.js", "/src/pre.js", "/src/post.js", "/game/Content", "/game/config.ini");
    }

    [Fact]
    public void StaticLibraries_HaveNoSideOutputsOrLinkInputs()
    {
        var builder = Builder();
        var link = Link(type: TargetType.StaticLibrary);

        builder.GetLinkSideOutputs(link).Should().BeEmpty();
        builder.GetLinkInputFiles(link).Should().BeEmpty();
    }

    [Fact]
    public void ShellFile_IsWrittenOnceToTheTemplateFolder()
    {
        var builder = new EmscriptenCommandBuilder { ShellTemplateDirectory = _root };

        var shell = builder.GetShellFile(WebAssemblyCodeGeneration.Default);

        Path.GetDirectoryName(shell).Should().Be(_root);
        File.ReadAllText(shell).Should().Contain("{{{ SCRIPT }}}").And.Contain("<canvas");
        builder.GetShellFile(WebAssemblyCodeGeneration.Default).Should().Be(shell);
    }

    [Fact]
    public void UnsupportedSettings_RejectWhatTheBrowserCannotRun()
    {
        var settings = CodeGenerationSettings.Default with
        {
            Sanitizers = Sanitizers.Thread,
            Coverage = true,
            WebAssembly = WebAssemblyCodeGeneration.Default with { Threads = false, Modularize = true }
        };

        var problems = new EmscriptenCommandBuilder().GetUnsupportedSettings(settings);

        problems.Should().Contain(problem => problem.Contains("thread sanitizer", StringComparison.Ordinal));
        problems.Should().Contain(problem => problem.Contains("coverage", StringComparison.Ordinal));
        problems.Should().Contain(problem => problem.Contains("MainOnWorker needs Threads", StringComparison.Ordinal));
        problems.Should().Contain(problem => problem.Contains("HtmlShell", StringComparison.Ordinal));
    }

    [Fact]
    public void UnsupportedSettings_WebGpuNeedsTheMinimumVersion()
    {
        new EmscriptenCommandBuilder { Version = "3.1.70" }.GetUnsupportedSettings(CodeGenerationSettings.Default)
            .Should().ContainSingle().Which.Should().Contain("WebGPU");
        new EmscriptenCommandBuilder { Version = "7.0.4" }.GetUnsupportedSettings(CodeGenerationSettings.Default)
            .Should().BeEmpty();
    }

    [Theory]
    [InlineData("-a 'b c' \"d e\"", new[] { "-a", "b c", "d e" })]
    [InlineData("-I/x/'y z'/w", new[] { "-I/x/y z/w" })]
    [InlineData("  ", new string[0])]
    public void SplitShellWords_ReadsPosixQuoting(string line, string[] words)
    {
        EmscriptenCommandBuilder.SplitShellWords(line).Should().Equal(words);
    }

    [Fact]
    public void Validate_AcceptsTheDefaults()
    {
        WebAssemblyCodeGeneration.Default.Validate().Should().BeEmpty();
    }

    [Fact]
    public void Validate_ChecksMemorySizes()
    {
        (WebAssemblyCodeGeneration.Default with { InitialMemory = 1000 }).Validate()
            .Should().ContainSingle().Which.Should().Contain("InitialMemory");
        (WebAssemblyCodeGeneration.Default with { MaximumMemory = 8L * 1024 * 1024 * 1024 }).Validate()
            .Should().ContainSingle().Which.Should().Contain("MaximumMemory");
        (WebAssemblyCodeGeneration.Default with { Async = WebAssemblyAsync.Asyncify }).Validate()
            .Should().ContainSingle().Which.Should().Contain("MainOnWorker");
    }

    private EmscriptenToolchain CreateToolchain(bool compileWithEmcc = false) => new(
        new SDKInfo
        {
            Version = "7.0.4",
            InstallPath = "/emsdk/upstream/emscripten",
            AdditionalPaths = new Dictionary<string, string>
            {
                [EmscriptenSDK.EmccKey] = "/emsdk/upstream/emscripten/emcc",
                [EmscriptenSDK.EmxxKey] = "/emsdk/upstream/emscripten/em++",
                [EmscriptenSDK.ClangKey] = "/emsdk/upstream/bin/clang++",
                [EmscriptenSDK.LlvmArKey] = "/emsdk/upstream/bin/llvm-ar"
            }
        },
        TargetArchitecture.Wasm32,
        compileWithEmcc,
        flags =>
        {
            lock (_queries) _queries.Add(flags);
            return FakeCompilerFlags;
        });

    // The toolchain's own builder writes the HTML template to the user's folder; this one writes it to the test's.
    private EmscriptenCommandBuilder Builder() => new()
    {
        Version = "7.0.4",
        ShellTemplateDirectory = _root,
        CompilerFlagsQuery = _ => FakeCompilerFlags
    };

    private static IReadOnlyList<string> Build(EmscriptenToolchain toolchain, CompileRequest request) =>
        toolchain.CommandBuilder.BuildCompileArguments(request, "/obj/Main.o.d");

    private static CompileRequest Compile(string source = "/src/Main.cpp", WebAssemblyCodeGeneration? wasm = null) => new()
    {
        SourceFile = source,
        OutputFile = Path.ChangeExtension(source.Replace("/src/", "/obj/", StringComparison.Ordinal), ".o"),
        Configuration = BuildConfiguration.Development,
        CodeGeneration = CodeGenerationSettings.Default with { WebAssembly = wasm ?? WebAssemblyCodeGeneration.Default }
    };

    private static LinkRequest Link(
        BuildConfiguration configuration = BuildConfiguration.Development,
        WebAssemblyCodeGeneration? wasm = null,
        WebAssemblyLinkInputs? inputs = null,
        TargetType type = TargetType.Executable) => new()
    {
        ObjectFiles = ["/obj/Main.o"],
        OutputFile = type == TargetType.Executable ? "/bin/Game.js" : "/bin/libGame.a",
        OutputType = type,
        Configuration = configuration,
        CodeGeneration = CodeGenerationSettings.Default with { WebAssembly = wasm ?? WebAssemblyCodeGeneration.Default },
        WebAssembly = inputs ?? WebAssemblyLinkInputs.Empty
    };
}
