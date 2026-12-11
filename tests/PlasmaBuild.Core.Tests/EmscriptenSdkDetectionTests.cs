// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Platforms.WebAssembly;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Emscripten detection against fake emsdk layouts, with the environment passed in rather than set process-wide.
/// </summary>
[Collection(EnvironmentVariableCollection.Name)]
public sealed class EmscriptenSdkDetectionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildEmscripten-{Guid.NewGuid():N}");
    private readonly Dictionary<string, string> _environment = new(StringComparer.Ordinal);
    private readonly EnvironmentScope _scope = new();

    public EmscriptenSdkDetectionTests()
    {
        Directory.CreateDirectory(_root);
        // An AutoSDK tree on the machine running the tests must not win over the fake layouts.
        _scope.Set("PLASMABUILD_SDK_ROOT", null);
    }

    public void Dispose()
    {
        _scope.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Emsdk_FindsTheUpstreamEmscriptenAndReadsItsVersion()
    {
        var emsdk = CreateEmsdk("emsdk", "7.0.4");
        _environment["EMSDK"] = emsdk;

        var info = CreateSdk().Detect()!;

        info.Should().NotBeNull();
        info.InstallPath.Should().Be(Path.Combine(emsdk, "upstream", "emscripten"));
        info.Version.Should().Be("7.0.4", "the quotes around the version in emscripten-version.txt are removed");
        info.Properties[EmscriptenSDK.EmsdkRootKey].Should().Be(emsdk);
        info.EnvironmentVariables["EMSDK"].Should().Be(emsdk);
    }

    [Fact]
    public void WithoutAVersionFile_AsksEmcc()
    {
        var emsdk = CreateEmsdk("no-version", "7.0.4");
        File.Delete(Path.Combine(emsdk, "upstream", "emscripten", "emscripten-version.txt"));
        _environment["EMSDK"] = emsdk;
        var asked = new List<string>();

        var info = new EmscriptenSDK(
            name => _environment.GetValueOrDefault(name),
            [],
            OperatingSystem.IsWindows(),
            emcc =>
            {
                asked.Add(emcc);
                return "emcc (Emscripten gcc/clang-like replacement + linker emulating GNU ld) 4.0.12 (abcdef)";
            }).Detect()!;

        info.Version.Should().Be("4.0.12");
        asked.Should().ContainSingle().Which.Should().Be(info.AdditionalPaths[EmscriptenSDK.EmccKey]);
    }

    [Fact]
    public void WithAVersionFile_DoesNotRunEmcc()
    {
        _environment["EMSDK"] = CreateEmsdk("versioned", "7.0.4");

        new EmscriptenSDK(name => _environment.GetValueOrDefault(name), [], OperatingSystem.IsWindows(),
            _ => throw new InvalidOperationException("emcc should not run")).Detect()!.Version.Should().Be("7.0.4");
    }

    [Fact]
    public void EmscriptenVariable_PointsAtTheEmscriptenFolderItself()
    {
        var emsdk = CreateEmsdk("legacy", "4.0.12");
        _environment["EMSCRIPTEN"] = Path.Combine(emsdk, "upstream", "emscripten");

        CreateSdk().FindEmscriptenDirectory().Should().Be(Path.Combine(emsdk, "upstream", "emscripten"));
    }

    [Fact]
    public void Emsdk_WinsOverTheEmscriptenVariable()
    {
        var first = CreateEmsdk("first", "7.0.4");
        var second = CreateEmsdk("second", "5.0.0");
        _environment["EMSDK"] = first;
        _environment["EMSCRIPTEN"] = Path.Combine(second, "upstream", "emscripten");

        CreateSdk().Detect()!.Version.Should().Be("7.0.4");
    }

    [Fact]
    public void EmccOnPath_IsFound()
    {
        var emsdk = CreateEmsdk("on-path", "7.0.4");
        var emscripten = Path.Combine(emsdk, "upstream", "emscripten");
        File.WriteAllText(Path.Combine(emscripten, OperatingSystem.IsWindows() ? "emcc.exe" : "emcc"), "");
        _environment["PATH"] = emscripten;

        CreateSdk().FindEmscriptenDirectory().Should().Be(emscripten);
    }

    [Fact]
    public void DefaultRoots_AreTriedLast()
    {
        var emsdk = CreateEmsdk("default", "7.0.4");
        _environment["EMSDK"] = Path.Combine(_root, "missing");

        CreateSdk(defaultRoots: [Path.Combine(_root, "absent"), emsdk]).FindEmscriptenDirectory()
            .Should().Be(Path.Combine(emsdk, "upstream", "emscripten"));
    }

    [Fact]
    public void NothingInstalled_DetectsNothing()
    {
        CreateSdk(defaultRoots: []).Detect().Should().BeNull();
    }

    [Fact]
    public void Describe_UsesTheToolsTheConfigurationNames()
    {
        var emsdk = CreateEmsdk("configured", "7.0.4");
        var llvm = Directory.CreateDirectory(Path.Combine(_root, "llvm", "bin")).FullName;
        var node = WriteFile(Path.Combine("node", "node"), "");
        File.WriteAllText(Path.Combine(emsdk, ".emscripten"), $"""
            LLVM_ROOT = '{llvm.Replace('\\', '/')}'
            NODE_JS = '{node.Replace('\\', '/')}'
            BINARYEN_ROOT = emsdk_path + '/upstream'
            """);
        _environment["EMSDK"] = emsdk;

        var info = CreateSdk(isWindows: false).Detect()!;

        Path.GetFullPath(info.AdditionalPaths[EmscriptenSDK.ClangKey]).Should().Be(Path.Combine(llvm, "clang++"));
        Path.GetFullPath(info.AdditionalPaths[EmscriptenSDK.LlvmArKey]).Should().Be(Path.Combine(llvm, "llvm-ar"));
        Path.GetFullPath(info.AdditionalPaths[EmscriptenSDK.NodeKey]).Should().Be(node);
        info.EnvironmentVariables["EM_CONFIG"].Should().Be(Path.Combine(emsdk, ".emscripten"));
        info.EnvironmentVariables["EMSDK_NODE"].Should().Be(info.AdditionalPaths[EmscriptenSDK.NodeKey]);
    }

    [Fact]
    public void Describe_WithoutConfiguration_UsesTheBundledLlvm()
    {
        var emsdk = CreateEmsdk("bundled", "7.0.4");
        _environment["EMSDK"] = emsdk;

        var info = CreateSdk(isWindows: false).Detect()!;

        info.AdditionalPaths[EmscriptenSDK.ClangKey].Should().Be(Path.Combine(emsdk, "upstream", "bin", "clang++"));
        info.AdditionalPaths[EmscriptenSDK.EmxxKey].Should().Be(Path.Combine(emsdk, "upstream", "emscripten", "em++"));
    }

    [Theory]
    [InlineData(true, ".exe")]
    [InlineData(false, ".bat")]
    public void Describe_OnWindows_PicksTheLauncherTheReleaseShips(bool hasExeLaunchers, string extension)
    {
        var emsdk = CreateEmsdk("windows", "7.0.4");
        var emscripten = Path.Combine(emsdk, "upstream", "emscripten");
        if (hasExeLaunchers) File.WriteAllText(Path.Combine(emscripten, "em++.exe"), "");
        _environment["EMSDK"] = emsdk;

        var info = CreateSdk(isWindows: true).Detect()!;

        info.AdditionalPaths[EmscriptenSDK.EmxxKey].Should().Be(Path.Combine(emscripten, "em++" + extension));
        info.AdditionalPaths[EmscriptenSDK.EmccKey].Should().Be(Path.Combine(emscripten, "emcc" + extension));
        info.AdditionalPaths[EmscriptenSDK.ClangKey].Should().EndWith("clang++.exe");
    }

    [Fact]
    public void ReadConfig_ReplacesTheConfigurationFolder()
    {
        var config = WriteFile(".emscripten", "LLVM_ROOT = '$CFGDIR/upstream/bin'\n# comment\nPYTHON = \"/usr/bin/python3\"\n");

        var values = EmscriptenSDK.ReadConfig(config);

        values["LLVM_ROOT"].Should().Be(Path.Combine(Path.GetDirectoryName(config)!, "upstream", "bin"));
        values["PYTHON"].Should().Be(Path.GetFullPath("/usr/bin/python3"));
    }

    [Theory]
    [InlineData("4.0.10", true)]
    [InlineData("7.0.4", true)]
    [InlineData("4.0.9", false)]
    [InlineData("3.1.74", false)]
    public void IsSupportedVersion_ComparesWithTheMinimum(string version, bool supported)
    {
        EmscriptenSDK.IsSupportedVersion(version).Should().Be(supported);
        var warning = EmscriptenSDK.GetVersionWarning(new SDKInfo { Version = version, InstallPath = "/emsdk" });
        (warning == null).Should().Be(supported);
    }

    [Fact]
    public void Sdk_TargetsWebAssemblyOnWasm32()
    {
        var sdk = CreateSdk();

        sdk.Platform.Should().Be(TargetPlatform.WebAssembly);
        sdk.SupportedArchitectures.Should().Equal(TargetArchitecture.Wasm32);
    }

    private EmscriptenSDK CreateSdk(IReadOnlyList<string>? defaultRoots = null, bool? isWindows = null) =>
        new(name => _environment.GetValueOrDefault(name), defaultRoots ?? [], isWindows ?? OperatingSystem.IsWindows());

    private string CreateEmsdk(string name, string version)
    {
        var emsdk = Path.Combine(_root, name);
        var emscripten = Directory.CreateDirectory(Path.Combine(emsdk, "upstream", "emscripten")).FullName;
        Directory.CreateDirectory(Path.Combine(emsdk, "upstream", "bin"));
        File.WriteAllText(Path.Combine(emscripten, "emcc.py"), "");
        File.WriteAllText(Path.Combine(emsdk, "emsdk.py"), "");
        File.WriteAllText(Path.Combine(emscripten, "emscripten-version.txt"), $"\"{version}\"\n");
        return emsdk;
    }

    private string WriteFile(string relativePath, string content)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }
}
