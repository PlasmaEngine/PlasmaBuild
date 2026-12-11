// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Platforms.WebAssembly;

/// <summary>
/// Arguments for Emscripten: clang compiles with the flags <c>em++ --cflags</c> reports, <c>em++</c> links with the
/// target's <see cref="WebAssemblyCodeGeneration"/> settings, and <c>llvm-ar</c> archives.
/// </summary>
public sealed partial class EmscriptenCommandBuilder : ClangCommandBuilder
{
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<string>>> _compilerFlags = new(StringComparer.Ordinal);

    /// <summary>
    /// Emscripten version, used to reject settings an older release lacks.
    /// </summary>
    public string Version { get; init; } = EmscriptenSDK.MinimumVersion;

    /// <summary>
    /// Runs <c>em++ --cflags</c> with the given code generation flags and returns its output line, or null when it
    /// fails. Null when sources compile through <c>em++</c> itself, which adds the flags on its own.
    /// </summary>
    public Func<IReadOnlyList<string>, string?>? CompilerFlagsQuery { get; init; }

    /// <summary>
    /// Folder PlasmaBuild's default HTML page is written to. Null uses the user's local application data folder.
    /// </summary>
    public string? ShellTemplateDirectory { get; init; }

    public override IReadOnlyList<string> BuildCompileArguments(CompileRequest request, string dependencyFile)
    {
        var args = base.BuildCompileArguments(request, dependencyFile).ToList();
        var codeGenerationFlags = GetWasmCompileFlags(request.CodeGeneration.WebAssembly, request.EnableExceptions).ToList();
        // Emscripten ports add their headers' folders; em++ takes the port flag itself, clang gets its folders.
        var portFlags = GetPortFlags(request.CodeGeneration.WebAssembly);
        if (CompilerFlagsQuery != null)
        {
            var queryFlags = codeGenerationFlags.Concat(GetSanitizerFlags(request.CodeGeneration)).Concat(portFlags).ToList();
            args.InsertRange(0, GetCompilerFlags(queryFlags));
        }
        else
        {
            codeGenerationFlags.AddRange(portFlags);
        }

        // After the base flags, so -fwasm-exceptions follows the base's handling of modules without exceptions.
        var firstInput = args.FindIndex(arg => arg.StartsWith("-I", StringComparison.Ordinal));
        args.InsertRange(firstInput < 0 ? args.Count : firstInput, codeGenerationFlags);
        return Normalize(args);
    }

    public override IReadOnlyList<string> BuildLinkArguments(LinkRequest request)
    {
        var wasm = request.CodeGeneration.WebAssembly;
        var args = base.BuildLinkArguments(request).ToList();
        // Only Debug links keep DWARF in the .wasm; Development gets a source map instead (below).
        if (request.Configuration != BuildConfiguration.Debug) args.RemoveAll(arg => arg == "-g");
        var outputIndex = args.FindIndex(arg => arg.StartsWith("-o ", StringComparison.Ordinal));
        if (outputIndex >= 0 && GetLinkedOutput(request) is var output && output != request.OutputFile)
            args[outputIndex] = $"-o \"{output}\"";

        args.AddRange(GetLinkConfigurationFlags(request));
        args.AddRange(GetWasmCompileFlags(wasm, enableExceptions: true));
        args.AddRange(GetWasmLinkFlags(request));
        args.AddRange(wasm.ExtraLinkerFlags);
        return Normalize(args);
    }

    public override IReadOnlyList<string> BuildArchiveArguments(ArchiveRequest request) =>
        Normalize(base.BuildArchiveArguments(request));

    public override IReadOnlyList<string> GetUnsupportedSettings(CodeGenerationSettings settings)
    {
        var unsupported = new List<string>(settings.WebAssembly.Validate());
        if (settings.Sanitizers.HasFlag(Sanitizers.Thread))
            unsupported.Add("The thread sanitizer is not supported for WebAssembly; use the address or undefined behaviour sanitizer.");
        if (settings.ProfileGuidedOptimization != ProfileGuidedOptimization.None)
            unsupported.Add("Profile-guided optimization is not supported for WebAssembly.");
        if (settings.Coverage)
            unsupported.Add("Code coverage is not supported for WebAssembly.");
        if (settings.WebAssembly.WebGpu && !EmscriptenSDK.IsSupportedVersion(Version))
            unsupported.Add($"WebGPU needs Emscripten {EmscriptenSDK.MinimumVersion} or newer (found {Version}); update emsdk or turn WebAssemblySettings.WebGpu off.");
        if (settings.WebAssembly.Modularize && settings.WebAssembly.HtmlShell)
            unsupported.Add("A modularized WebAssembly loader cannot use the generated HTML page; turn WebAssemblySettings.HtmlShell off.");
        return unsupported;
    }

    public override IReadOnlyList<string> GetLinkSideOutputs(LinkRequest request)
    {
        if (request.OutputType != TargetType.Executable) return [];

        var wasm = request.CodeGeneration.WebAssembly;
        var basePath = Path.ChangeExtension(request.OutputFile, null);
        var outputs = new List<string> { basePath + ".wasm", basePath + ".wasm.map", basePath + ".symbols" };
        if (UsesHtmlShell(request)) outputs.Add(basePath + ".html");
        if (wasm.PreloadFiles.Count > 0) outputs.Add(basePath + ".data");
        if (wasm.AudioWorklet) outputs.Add(basePath + ".aw.js");
        // Releases before 3.1.58 wrote a separate pthread worker script.
        if (wasm.Threads) outputs.Add(basePath + ".worker.js");
        return outputs;
    }

    public override IReadOnlyList<string> GetLinkInputFiles(LinkRequest request)
    {
        if (request.OutputType != TargetType.Executable) return [];

        var wasm = request.CodeGeneration.WebAssembly;
        var inputs = new List<string>();
        if (UsesHtmlShell(request)) inputs.Add(GetShellFile(wasm));
        inputs.AddRange(request.WebAssembly.JsLibraries);
        inputs.AddRange(request.WebAssembly.PreJs);
        inputs.AddRange(request.WebAssembly.PostJs);
        inputs.AddRange(wasm.PreloadFiles.Select(file => file.Source));
        inputs.AddRange(wasm.EmbedFiles.Select(file => file.Source));
        return inputs;
    }

    // Emscripten adds its target and sysroot itself (em++) or through the --cflags flags (clang).
    protected override void AddTargetArguments(List<string> args)
    {
    }

    // Development is profiled: -O2 is what Shipping-like performance looks like without its link-time costs.
    protected override string GetOptimizationFlag(OptimizationLevel optimization) => optimization switch
    {
        OptimizationLevel.Development => "-O2",
        _ => base.GetOptimizationFlag(optimization)
    };

    /// <summary>
    /// The file <c>em++</c> is asked to write: the HTML page when the program gets one (Emscripten then also writes
    /// the <c>.js</c> next to it), else the requested output.
    /// </summary>
    public static string GetLinkedOutput(LinkRequest request) =>
        UsesHtmlShell(request) ? Path.ChangeExtension(request.OutputFile, ".html") : request.OutputFile;

    private static bool UsesHtmlShell(LinkRequest request) =>
        request.OutputType == TargetType.Executable && request.CodeGeneration.WebAssembly.HtmlShell;

    /// <summary>
    /// Flags every object and the link must agree on: threads, SIMD and the exception model.
    /// </summary>
    private static IEnumerable<string> GetWasmCompileFlags(WebAssemblyCodeGeneration wasm, bool enableExceptions)
    {
        if (wasm.Threads) yield return "-pthread";
        if (wasm.Simd) yield return "-msimd128";
        if (!enableExceptions) yield break;

        switch (wasm.Exceptions)
        {
            case WebAssemblyExceptions.Wasm:
                yield return "-fwasm-exceptions";
                break;
            case WebAssemblyExceptions.JavaScript:
                yield return "-fexceptions";
                break;
            case WebAssemblyExceptions.Disabled:
                yield return "-fno-exceptions";
                break;
        }
    }

    /// <summary>
    /// Emscripten ports the settings use: Dawn's WebGPU bindings.
    /// </summary>
    private static IReadOnlyList<string> GetPortFlags(WebAssemblyCodeGeneration wasm) =>
        wasm.WebGpu ? ["--use-port=emdawnwebgpu"] : [];

    private static IEnumerable<string> GetSanitizerFlags(CodeGenerationSettings settings) =>
        settings.Sanitizers == Sanitizers.None ? [] : [$"-fsanitize={string.Join(",", GetSanitizerNames(settings.Sanitizers))}"];

    /// <summary>
    /// What each configuration adds to the link: the optimization level (Binaryen runs at link time), debug
    /// information, runtime assertions and minification.
    /// </summary>
    private static IEnumerable<string> GetLinkConfigurationFlags(LinkRequest request)
    {
        switch (request.Configuration)
        {
            case BuildConfiguration.Debug:
                yield return "-O0";
                yield return "-sASSERTIONS=2";
                yield return "-sSTACK_OVERFLOW_CHECK=2";
                break;
            case BuildConfiguration.Development:
                yield return "-O2";
                yield return "-sASSERTIONS=1";
                // Function names for the browser profiler, and a source map back to the C++ lines.
                yield return "--profiling-funcs";
                if (request.OutputType == TargetType.Executable) yield return "-gsource-map";
                break;
            case BuildConfiguration.Release:
                yield return "-O2";
                yield return "-sASSERTIONS=0";
                break;
            case BuildConfiguration.Shipping:
                yield return "-O3";
                yield return "-sASSERTIONS=0";
                if (request.OutputType == TargetType.Executable)
                {
                    // Minifies the JavaScript loader, and leaves out the code that would run it in Node.js or a shell.
                    yield return "--closure=1";
                    yield return "-sENVIRONMENT=web,worker";
                }
                break;
        }
    }

    private IEnumerable<string> GetWasmLinkFlags(LinkRequest request)
    {
        var wasm = request.CodeGeneration.WebAssembly;
        if (wasm.Threads)
        {
            yield return wasm.ThreadPoolSize is { } poolSize
                ? $"-sPTHREAD_POOL_SIZE={poolSize.ToString(CultureInfo.InvariantCulture)}"
                : "-sPTHREAD_POOL_SIZE=navigator.hardwareConcurrency";
        }

        if (wasm.MainOnWorker && wasm.Threads)
        {
            yield return "-sPROXY_TO_PTHREAD";
            // main() returning ends the program, as it does natively.
            yield return "-sEXIT_RUNTIME";
            if (wasm.WebGpu || wasm.WebGL != WebGLVersion.None) yield return "-sOFFSCREENCANVAS_SUPPORT";
        }

        yield return $"-sMALLOC={GetAllocatorName(wasm.Allocator)}";
        yield return $"-sINITIAL_MEMORY={wasm.InitialMemory.ToString(CultureInfo.InvariantCulture)}";
        if (wasm.AllowMemoryGrowth)
        {
            yield return "-sALLOW_MEMORY_GROWTH";
            yield return $"-sMAXIMUM_MEMORY={wasm.MaximumMemory.ToString(CultureInfo.InvariantCulture)}";
            // Growth with threads is a documented, chosen trade-off (see WebAssemblyTargetSettings.AllowMemoryGrowth).
            if (wasm.Threads) yield return "-Wno-pthreads-mem-growth";
        }

        if (wasm.StackSize is { } stackSize)
            yield return $"-sSTACK_SIZE={stackSize.ToString(CultureInfo.InvariantCulture)}";

        if (wasm.AudioWorklet)
        {
            yield return "-sAUDIO_WORKLET";
            yield return "-sWASM_WORKERS";
        }

        switch (wasm.Async)
        {
            case WebAssemblyAsync.Jspi:
                yield return "-sJSPI";
                break;
            case WebAssemblyAsync.Asyncify:
                yield return "-sASYNCIFY";
                break;
        }

        if (request.OutputType != TargetType.Executable) yield break;

        foreach (var port in GetPortFlags(wasm)) yield return port;
        if (wasm.WebGL == WebGLVersion.WebGL2)
        {
            yield return "-sMIN_WEBGL_VERSION=2";
            yield return "-sMAX_WEBGL_VERSION=2";
        }

        if (UsesHtmlShell(request)) yield return $"--shell-file \"{GetShellFile(wasm)}\"";

        foreach (var file in wasm.PreloadFiles)
            yield return $"--preload-file \"{FormatFileMapping(file)}\"";
        foreach (var file in wasm.EmbedFiles)
            yield return $"--embed-file \"{FormatFileMapping(file)}\"";

        if (wasm.Modularize)
        {
            yield return "-sMODULARIZE";
            yield return "-sEXPORT_ES6";
            if (wasm.ExportName != null) yield return $"-sEXPORT_NAME={wasm.ExportName}";
        }

        var exportedFunctions = new[] { "main" }
            .Concat(wasm.ExportedFunctions)
            .Concat(request.WebAssembly.ExportedFunctions)
            .Select(name => name.StartsWith('_') ? name : "_" + name)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (exportedFunctions.Count > 1)
            yield return $"-sEXPORTED_FUNCTIONS={string.Join(",", exportedFunctions)}";
        if (wasm.ExportedRuntimeMethods.Count > 0)
            yield return $"-sEXPORTED_RUNTIME_METHODS={string.Join(",", wasm.ExportedRuntimeMethods)}";

        foreach (var library in request.WebAssembly.JsLibraries)
            yield return $"--js-library \"{library}\"";
        foreach (var script in request.WebAssembly.PreJs)
            yield return $"--pre-js \"{script}\"";
        foreach (var script in request.WebAssembly.PostJs)
            yield return $"--post-js \"{script}\"";
    }

    private static string GetAllocatorName(WebAssemblyAllocator allocator) => allocator switch
    {
        WebAssemblyAllocator.DlMalloc => "dlmalloc",
        WebAssemblyAllocator.EmMalloc => "emmalloc",
        _ => "mimalloc"
    };

    // Without a mount path a file or folder appears at the root under its own name.
    private static string FormatFileMapping(WebAssemblyFile file)
    {
        var source = file.Source.TrimEnd('/', '\\');
        var mount = file.MountPath ?? "/" + Path.GetFileName(source);
        return $"{source}@{mount}";
    }

    /// <summary>
    /// The HTML template of a program: the target's own, else PlasmaBuild's, written once per template version.
    /// </summary>
    public string GetShellFile(WebAssemblyCodeGeneration wasm)
    {
        if (wasm.ShellFile != null) return wasm.ShellFile;

        var directory = ShellTemplateDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "PlasmaBuild",
            "WebAssembly");
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(WebAssemblyShell.Template)))[..12];
        var path = Path.Combine(directory, $"shell-{hash.ToLowerInvariant()}.html");
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(directory);
            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporary, WebAssemblyShell.Template);
            try
            {
                File.Move(temporary, path, overwrite: false);
            }
            catch (IOException) when (File.Exists(path))
            {
                File.Delete(temporary);
            }
        }

        return path;
    }

    /// <summary>
    /// The flags <c>em++ --cflags</c> reports for <paramref name="codeGenerationFlags"/>, asked once per combination.
    /// </summary>
    private IReadOnlyList<string> GetCompilerFlags(IReadOnlyList<string> codeGenerationFlags)
    {
        var key = string.Join('\n', codeGenerationFlags);
        return _compilerFlags.GetOrAdd(key, _ => new Lazy<IReadOnlyList<string>>(() =>
        {
            var output = CompilerFlagsQuery!(codeGenerationFlags);
            if (string.IsNullOrWhiteSpace(output))
            {
                throw new InvalidOperationException(
                    $"Could not get the compile flags from 'em++ --cflags'. Check the Emscripten installation, or set {EmscriptenToolchain.CompilerVariable}=emcc to compile through em++.");
            }

            return SplitShellWords(output).Select(QuoteArgument).ToList();
        })).Value;
    }

    /// <summary>
    /// Splits a line the way a POSIX shell does (<c>shlex.join</c> output): single quotes are literal, double quotes
    /// and backslashes escape.
    /// </summary>
    public static IReadOnlyList<string> SplitShellWords(string line)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var inWord = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            switch (character)
            {
                case '\'':
                    inWord = true;
                    var end = line.IndexOf('\'', index + 1);
                    if (end < 0) end = line.Length;
                    word.Append(line, index + 1, end - index - 1);
                    index = end;
                    break;
                case '"':
                    inWord = true;
                    for (index++; index < line.Length && line[index] != '"'; index++)
                    {
                        if (line[index] == '\\' && index + 1 < line.Length && line[index + 1] is '"' or '\\' or '$' or '`')
                            index++;
                        word.Append(line[index]);
                    }

                    break;
                case '\\' when index + 1 < line.Length:
                    inWord = true;
                    word.Append(line[++index]);
                    break;
                case ' ' or '\t':
                    if (inWord) words.Add(word.ToString());
                    word.Clear();
                    inWord = false;
                    break;
                default:
                    inWord = true;
                    word.Append(character);
                    break;
            }
        }

        if (inWord) words.Add(word.ToString());
        return words;
    }

    private static string QuoteArgument(string argument) =>
        argument.Contains(' ') || argument.Contains('\t') ? $"\"{argument}\"" : argument;

    /// <summary>
    /// On Windows, clang reads response files with Windows rules and em++ (Python) with POSIX rules. Arguments with
    /// forward slashes and no other backslashes read the same both ways, so backslashes that do not escape a quote
    /// become forward slashes.
    /// </summary>
    private static IReadOnlyList<string> Normalize(IReadOnlyList<string> args) =>
        OperatingSystem.IsWindows() ? args.Select(arg => BackslashOutsideQuoteEscape().Replace(arg, "/")).ToList() : args;

    [GeneratedRegex(@"\\(?!"")")]
    private static partial Regex BackslashOutsideQuoteEscape();
}
