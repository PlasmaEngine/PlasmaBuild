// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Platforms.WebAssembly;

/// <summary>
/// Emscripten toolchain for <see cref="TargetPlatform.WebAssembly"/>. Sources compile with emsdk's <c>clang++</c>
/// directly, using the flags <c>em++ --cflags</c> reports, which skips a Python start per file; programs link with
/// <c>em++</c> (wasm-ld, Binaryen and the JavaScript loader); libraries archive with <c>llvm-ar</c>.
/// </summary>
public sealed class EmscriptenToolchain : ClangToolchainBase
{
    /// <summary>
    /// Environment variable that, set to <c>emcc</c>, compiles through <c>em++</c> instead of calling clang directly.
    /// </summary>
    public const string CompilerVariable = "PLASMABUILD_EMSCRIPTEN_COMPILER";

    public EmscriptenToolchain(SDKInfo sdkInfo, TargetArchitecture architecture)
        : this(
            sdkInfo,
            architecture,
            UsesEmccToCompile(System.Environment.GetEnvironmentVariable(CompilerVariable)) || !CanQueryCompilerFlags(sdkInfo),
            null)
    {
    }

    /// <summary>
    /// Creates the toolchain with its own way of asking <c>em++</c> for compile flags, for tests.
    /// </summary>
    /// <param name="sdkInfo">The detected Emscripten.</param>
    /// <param name="architecture">The target architecture; only <see cref="TargetArchitecture.Wasm32"/>.</param>
    /// <param name="compileWithEmcc">Whether sources compile through <c>em++</c> instead of clang.</param>
    /// <param name="queryCompilerFlags">Runs <c>em++ --cflags</c> with the given flags and returns its output; null
    /// runs the real tool.</param>
    public EmscriptenToolchain(
        SDKInfo sdkInfo,
        TargetArchitecture architecture,
        bool compileWithEmcc,
        Func<IReadOnlyList<string>, string?>? queryCompilerFlags)
        : base(CreateSettings(sdkInfo, architecture, compileWithEmcc, queryCompilerFlags))
    {
        SdkInfo = sdkInfo;
        CompilesWithEmcc = compileWithEmcc;
    }

    /// <summary>
    /// The Emscripten this toolchain uses.
    /// </summary>
    public SDKInfo SdkInfo { get; }

    /// <summary>
    /// Whether sources compile through <c>em++</c> rather than clang.
    /// </summary>
    public bool CompilesWithEmcc { get; }

    /// <summary>
    /// Node.js bundled with emsdk, or null.
    /// </summary>
    public string? NodePath => SdkInfo.AdditionalPaths.GetValueOrDefault(EmscriptenSDK.NodeKey);

    // Assembly sources would need Emscripten's target flags; WebAssembly modules have none.
    public override IAssembler? Assembler => null;

    // A program's linked libraries are archives; there are no import libraries.
    public override string GetImportLibraryFileName(string outputName, TargetType targetType) => outputName + StaticLibraryExtension;

    /// <summary>
    /// Whether a <see cref="CompilerVariable"/> value asks to compile through <c>em++</c>.
    /// </summary>
    public static bool UsesEmccToCompile(string? value) =>
        value?.Trim().ToLowerInvariant() is "emcc" or "em++";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> FlagQueryResults =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <c>em++ --cflags</c> works with this Emscripten, checked once per installation. When it does not,
    /// sources compile through <c>em++</c>, which is slower but needs no flags from it.
    /// </summary>
    private static bool CanQueryCompilerFlags(SDKInfo sdkInfo)
    {
        var emxx = sdkInfo.AdditionalPaths[EmscriptenSDK.EmxxKey];
        var environment = new Dictionary<string, string>(sdkInfo.EnvironmentVariables);
        return FlagQueryResults.GetOrAdd(emxx, _ => RunCompilerFlagsQuery(emxx, [], environment) != null);
    }

    private static ClangToolchainSettings CreateSettings(
        SDKInfo sdkInfo,
        TargetArchitecture architecture,
        bool compileWithEmcc,
        Func<IReadOnlyList<string>, string?>? queryCompilerFlags)
    {
        if (architecture != TargetArchitecture.Wasm32)
            throw new ArgumentException($"Emscripten builds Wasm32 only, not {architecture}.", nameof(architecture));

        var emxx = sdkInfo.AdditionalPaths[EmscriptenSDK.EmxxKey];
        var environment = new Dictionary<string, string>(sdkInfo.EnvironmentVariables);
        var commandBuilder = new EmscriptenCommandBuilder
        {
            Version = sdkInfo.Version,
            CompilerFlagsQuery = compileWithEmcc ? null : queryCompilerFlags ?? (flags => RunCompilerFlagsQuery(emxx, flags, environment))
        };

        return new ClangToolchainSettings
        {
            Platform = TargetPlatform.WebAssembly,
            Architecture = architecture,
            Name = "Emscripten",
            Version = sdkInfo.Version,
            CompilerPath = compileWithEmcc ? emxx : sdkInfo.AdditionalPaths[EmscriptenSDK.ClangKey],
            LinkerPath = emxx,
            ArchiverPath = sdkInfo.AdditionalPaths[EmscriptenSDK.LlvmArKey],
            CommandBuilder = commandBuilder,
            ExecutableExtension = ".js",
            SharedLibraryExtension = ".wasm",
            StaticLibraryExtension = ".a",
            Environment = environment
        };
    }

    /// <summary>
    /// Runs <c>em++ --cflags</c> and returns the last line it prints, or null when it fails.
    /// </summary>
    private static string? RunCompilerFlagsQuery(string emxx, IReadOnlyList<string> flags, IReadOnlyDictionary<string, string> environment)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = emxx,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("--cflags");
            foreach (var flag in flags) startInfo.ArgumentList.Add(flag);
            foreach (var (name, value) in environment) startInfo.Environment[name] = value;

            using var process = Process.Start(startInfo);
            if (process == null) return null;

            var errorTask = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            _ = errorTask.Result;
            return process.ExitCode == 0
                ? output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault()
                : null;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
