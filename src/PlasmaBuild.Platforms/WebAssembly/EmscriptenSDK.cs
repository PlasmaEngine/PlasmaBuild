// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Platforms.WebAssembly;

/// <summary>
/// Finds an Emscripten installation for <see cref="TargetPlatform.WebAssembly"/>: an emsdk checkout, a Homebrew
/// install or an <see cref="SdkRoot"/> tree. emsdk's <c>emsdk_env</c> script is not needed; the variables it would
/// set come from the installation itself.
/// </summary>
/// <remarks>
/// Searched in order: <c>PLASMABUILD_SDK_ROOT</c> (<c>Host&lt;Os&gt;/Emscripten/&lt;version&gt;</c>), <c>EMSDK</c>,
/// <c>EMSCRIPTEN</c>, <c>emcc</c> on <c>PATH</c>, then <c>~/emsdk</c>, <c>C:\emsdk</c>, <c>/opt/emsdk</c> and
/// Homebrew's emscripten.
/// </remarks>
public sealed partial class EmscriptenSDK : IPlatformSDK
{
    /// <summary>
    /// Oldest Emscripten release PlasmaBuild is tested with; the <c>emdawnwebgpu</c> WebGPU port needs it. Older
    /// releases are still used, with warning PB1015.
    /// </summary>
    public const string MinimumVersion = "4.0.10";

    /// <summary>
    /// Folder name of Emscripten in an <see cref="SdkRoot"/> tree.
    /// </summary>
    public const string SdkRootFolder = "Emscripten";

    /// <summary>
    /// <see cref="SDKInfo.AdditionalPaths"/> keys.
    /// </summary>
    public const string EmccKey = "EmccPath";
    public const string EmxxKey = "EmxxPath";
    public const string ClangKey = "ClangPath";
    public const string LlvmArKey = "LlvmArPath";
    public const string NodeKey = "NodePath";
    public const string PythonKey = "PythonPath";

    /// <summary>
    /// <see cref="SDKInfo.Properties"/> key of the emsdk checkout, when Emscripten is part of one.
    /// </summary>
    public const string EmsdkRootKey = "EmsdkRoot";

    private readonly Func<string, string?> _getEnvironment;
    private readonly IReadOnlyList<string>? _defaultRoots;
    private readonly bool _isWindows;
    private readonly Func<string, string?> _queryVersion;

    public EmscriptenSDK()
        : this(Environment.GetEnvironmentVariable, null, OperatingSystem.IsWindows(), emcc => File.Exists(emcc) ? Unix.HostTools.GetVersionLine(emcc) : null)
    {
    }

    /// <summary>
    /// Creates a detector with its own environment and default folders, for tests.
    /// </summary>
    /// <param name="getEnvironment">Reads an environment variable.</param>
    /// <param name="defaultRoots">emsdk or Emscripten folders tried last; null uses the usual locations.</param>
    /// <param name="isWindows">Whether to look for the Windows tool names (<c>emcc.bat</c>, <c>clang++.exe</c>).</param>
    /// <param name="queryVersion">Runs <c>emcc --version</c> and returns its first line, for an Emscripten without
    /// <c>emscripten-version.txt</c>; null never runs it.</param>
    public EmscriptenSDK(
        Func<string, string?> getEnvironment,
        IReadOnlyList<string>? defaultRoots,
        bool isWindows,
        Func<string, string?>? queryVersion = null)
    {
        _getEnvironment = getEnvironment;
        _defaultRoots = defaultRoots;
        _isWindows = isWindows;
        _queryVersion = queryVersion ?? (_ => null);
    }

    public TargetPlatform Platform => TargetPlatform.WebAssembly;

    public string Name => "Emscripten";

    public bool IsAvailable => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    public IReadOnlyList<TargetArchitecture> SupportedArchitectures => [TargetArchitecture.Wasm32];

    /// <summary>
    /// Whether <paramref name="version"/> is at least <see cref="MinimumVersion"/>.
    /// </summary>
    public static bool IsSupportedVersion(string version) =>
        VersionStringComparer.Instance.Compare(version, MinimumVersion) >= 0;

    /// <summary>
    /// The PB1015 warning for an Emscripten older than <see cref="MinimumVersion"/>, or null.
    /// </summary>
    public static string? GetVersionWarning(SDKInfo info) => IsSupportedVersion(info.Version)
        ? null
        : $"Emscripten {info.Version} at {info.InstallPath} is older than {MinimumVersion}, the oldest release PlasmaBuild is tested with; WebGPU (emdawnwebgpu) needs {MinimumVersion} or newer.";

    public SDKInfo? Detect()
    {
        var directory = FindEmscriptenDirectory();
        return directory == null ? null : Describe(directory);
    }

    public IToolchain CreateToolchain(TargetArchitecture architecture, SDKInfo sdkInfo) =>
        new EmscriptenToolchain(sdkInfo, architecture);

    /// <summary>
    /// The Emscripten folder (the one holding <c>emcc.py</c>), or null.
    /// </summary>
    public string? FindEmscriptenDirectory()
    {
        if (SdkRoot.Directory is { } root && SdkRoot.TryResolve(root, SdkRootFolder, null) is { } install &&
            FromRoot(install.Directory) is { } fromSdkRoot)
            return fromSdkRoot;

        if (GetVariable("EMSDK") is { } emsdk && FromRoot(emsdk) is { } fromEmsdk)
            return fromEmsdk;

        if (GetVariable("EMSCRIPTEN") is { } emscripten && FromRoot(emscripten) is { } fromEmscripten)
            return fromEmscripten;

        var emccOnPath = _isWindows ? FindOnPath("emcc.exe") ?? FindOnPath("emcc.bat") : FindOnPath("emcc");
        if (emccOnPath is { } emcc && FromRoot(ResolveLink(Path.GetDirectoryName(emcc)!, emcc)) is { } fromPath)
            return fromPath;

        return GetDefaultRoots().Select(FromRoot).FirstOrDefault(directory => directory != null);
    }

    /// <summary>
    /// Describes the Emscripten in <paramref name="emscriptenDirectory"/>: its version, tools and the environment its
    /// tools need.
    /// </summary>
    public SDKInfo Describe(string emscriptenDirectory)
    {
        emscriptenDirectory = Path.GetFullPath(emscriptenDirectory);
        var emsdkRoot = GetEmsdkRoot(emscriptenDirectory);
        var configFile = FindConfigFile(emscriptenDirectory, emsdkRoot);
        var config = configFile == null ? new Dictionary<string, string>() : ReadConfig(configFile);

        var llvmRoot = config.GetValueOrDefault("LLVM_ROOT") is { } configuredLlvm && Directory.Exists(configuredLlvm)
            ? configuredLlvm
            : Path.GetFullPath(Path.Combine(emscriptenDirectory, "..", "bin"));
        var node = config.GetValueOrDefault("NODE_JS") is { } configuredNode && File.Exists(configuredNode)
            ? configuredNode
            : GetVariable("EMSDK_NODE") is { } nodeVariable && File.Exists(nodeVariable)
                ? nodeVariable
                : _isWindows
                    ? FindBundledTool(emsdkRoot, "node", "node.exe") ?? FindBundledTool(emsdkRoot, "node", Path.Combine("bin", "node.exe"))
                    : FindBundledTool(emsdkRoot, "node", Path.Combine("bin", "node"));
        var python = GetVariable("EMSDK_PYTHON") is { } pythonVariable && File.Exists(pythonVariable)
            ? pythonVariable
            : config.GetValueOrDefault("PYTHON") is { } configuredPython && File.Exists(configuredPython)
                ? configuredPython
                : _isWindows ? FindBundledTool(emsdkRoot, "python", "python.exe") : null;

        var executable = _isWindows ? ".exe" : "";
        // Newer Windows releases start their tools with .exe launchers, older ones with .bat scripts.
        var script = !_isWindows ? "" : File.Exists(Path.Combine(emscriptenDirectory, "em++.exe")) ? ".exe" : ".bat";
        var emcc = Path.Combine(emscriptenDirectory, "emcc" + script);
        var version = ReadVersion(emscriptenDirectory);
        if (version == "unknown" && _queryVersion(emcc) is { } versionLine && VersionNumber().Match(versionLine) is { Success: true } match)
            version = match.Value;

        var info = new SDKInfo
        {
            Version = version,
            InstallPath = emscriptenDirectory,
            AdditionalPaths = new Dictionary<string, string>
            {
                [EmccKey] = emcc,
                [EmxxKey] = Path.Combine(emscriptenDirectory, "em++" + script),
                [ClangKey] = Path.Combine(llvmRoot, "clang++" + executable),
                [LlvmArKey] = Path.Combine(llvmRoot, "llvm-ar" + executable)
            }
        };

        if (emsdkRoot != null)
        {
            info.Properties[EmsdkRootKey] = emsdkRoot;
            info.EnvironmentVariables["EMSDK"] = emsdkRoot;
        }

        if (configFile != null) info.EnvironmentVariables["EM_CONFIG"] = configFile;
        if (node != null)
        {
            info.AdditionalPaths[NodeKey] = node;
            info.EnvironmentVariables["EMSDK_NODE"] = node;
        }

        if (python != null)
        {
            info.AdditionalPaths[PythonKey] = python;
            info.EnvironmentVariables["EMSDK_PYTHON"] = python;
        }

        // PATH is left alone: the environment is part of every action's cache key, and Emscripten finds node and
        // Python through EMSDK_NODE and EMSDK_PYTHON.

        return info;
    }

    /// <summary>
    /// The version in <c>emscripten-version.txt</c> (written with quotes, as <c>"4.0.10"</c>).
    /// </summary>
    public static string ReadVersion(string emscriptenDirectory)
    {
        var file = Path.Combine(emscriptenDirectory, "emscripten-version.txt");
        var version = File.Exists(file) ? File.ReadLines(file).FirstOrDefault()?.Trim().Trim('"', '\'').Trim() : null;
        return string.IsNullOrEmpty(version) ? "unknown" : version;
    }

    /// <summary>
    /// Settings of an Emscripten configuration file (<c>.emscripten</c>): <c>NAME = 'value'</c> lines, with
    /// <c>$CFGDIR</c> replaced by the file's folder.
    /// </summary>
    public static Dictionary<string, string> ReadConfig(string configFile)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(configFile))!;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(configFile))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0 || line.TrimStart().StartsWith('#')) continue;

            var name = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (value.Length < 2 || value[0] is not ('\'' or '"') || value[^1] != value[0]) continue;

            values[name] = Path.GetFullPath(value[1..^1].Replace("$CFGDIR", directory, StringComparison.Ordinal));
        }

        return values;
    }

    private string? FromRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string[] candidates =
        [
            path,
            Path.Combine(path, "upstream", "emscripten"),
            Path.Combine(path, "libexec"),
            Path.Combine(path, "emscripten")
        ];
        return candidates.Select(Path.GetFullPath).FirstOrDefault(IsEmscriptenDirectory);
    }

    // Package managers may leave out emscripten-version.txt; emcc.py is always there.
    private static bool IsEmscriptenDirectory(string directory) =>
        File.Exists(Path.Combine(directory, "emcc.py"));

    // An emsdk checkout keeps Emscripten in <emsdk>/upstream/emscripten.
    private static string? GetEmsdkRoot(string emscriptenDirectory)
    {
        var upstream = Path.GetDirectoryName(emscriptenDirectory);
        if (upstream == null || !string.Equals(Path.GetFileName(upstream), "upstream", StringComparison.OrdinalIgnoreCase))
            return null;

        var root = Path.GetDirectoryName(upstream);
        return root != null && (File.Exists(Path.Combine(root, "emsdk.py")) || File.Exists(Path.Combine(root, ".emscripten")))
            ? root
            : null;
    }

    private string? FindConfigFile(string emscriptenDirectory, string? emsdkRoot)
    {
        if (GetVariable("EM_CONFIG") is { } configured && File.Exists(configured))
            return Path.GetFullPath(configured);

        return new[] { emsdkRoot, emscriptenDirectory }
            .Where(directory => directory != null)
            .Select(directory => Path.Combine(directory!, ".emscripten"))
            .FirstOrDefault(File.Exists);
    }

    // emsdk installs node and Python as <emsdk>/<tool>/<version>/...; the newest wins.
    private static string? FindBundledTool(string? emsdkRoot, string toolFolder, string relativePath)
    {
        if (emsdkRoot == null) return null;
        var folder = Path.Combine(emsdkRoot, toolFolder);
        if (!Directory.Exists(folder)) return null;

        return Directory.GetDirectories(folder)
            .OrderByDescending(Path.GetFileName, VersionStringComparer.Instance)
            .Select(version => Path.Combine(version, relativePath))
            .FirstOrDefault(File.Exists);
    }

    private IEnumerable<string> GetDefaultRoots()
    {
        if (_defaultRoots != null) return _defaultRoots;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return _isWindows
            ? [Path.Combine(home, "emsdk"), @"C:\emsdk"]
            : [Path.Combine(home, "emsdk"), "/opt/emsdk", "/usr/local/emsdk", "/opt/homebrew/opt/emscripten", "/usr/local/opt/emscripten", "/usr/lib/emscripten"];
    }

    private string? FindOnPath(string fileName)
    {
        var path = GetVariable("PATH");
        if (path == null) return null;

        return path.Split(_isWindows ? ';' : ':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(directory => Path.Combine(directory.Trim('"'), fileName))
            .FirstOrDefault(File.Exists);
    }

    // Package managers put a link to emcc on PATH; Emscripten is where the link points.
    private static string ResolveLink(string directory, string file)
    {
        try
        {
            return new FileInfo(file).ResolveLinkTarget(returnFinalTarget: true) is { } target
                ? Path.GetDirectoryName(target.FullName) ?? directory
                : directory;
        }
        catch (IOException)
        {
            return directory;
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b\d+\.\d+\.\d+\b")]
    private static partial System.Text.RegularExpressions.Regex VersionNumber();

    private string? GetVariable(string name) => _getEnvironment(name) is { Length: > 0 } value ? value : null;
}
