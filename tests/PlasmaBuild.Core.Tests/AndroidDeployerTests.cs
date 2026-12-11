// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Platforms;
using PlasmaBuild.Platforms.Android;

namespace PlasmaBuild.Core.Tests;

[Collection(PlatformRegistryCollection.Name)]
public sealed class AndroidDeployerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildAndroidDeployTests-{Guid.NewGuid():N}");
    private readonly Dictionary<string, string> _environment = new(StringComparer.Ordinal);
    private readonly List<string> _output = [];
    private readonly List<string> _errors = [];
    private readonly string _adb;

    public AndroidDeployerTests()
    {
        static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
        _adb = WriteFile(Path.Combine("sdk", "platform-tools", Exe("adb")), "");
        foreach (var tool in new[] { "java", "keytool", "jarsigner" })
        {
            WriteFile(Path.Combine("jdk", "bin", Exe(tool)), "");
        }

        _environment["ANDROID_HOME"] = Path.Combine(_root, "sdk");
        _environment["JAVA_HOME"] = Path.Combine(_root, "jdk");
        _environment["ANDROID_USER_HOME"] = Path.Combine(_root, "user-android");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void BuiltInPlatformExtensions_ProvideTheAndroidDeployer()
    {
        PlatformFactory.GetDeployer(TargetPlatform.Android).Should().BeOfType<AndroidDeployer>();
    }

    [Fact]
    public async Task Deploy_Apk_InstallsItWithAdbOnTheRequestedDevice()
    {
        var apk = WriteFile("Binaries/Android_Development/Game.apk", "apk");
        var tools = new ScriptedTools();

        var exitCode = await CreateDeployer(tools).DeployAsync(CreateRequest(CreateTarget(), device: "emulator-5554"));

        exitCode.Should().Be(0, string.Join(Environment.NewLine, _errors));
        tools.Calls.Should().ContainSingle().Which.Should().Be((_adb, $"-s emulator-5554 install -r -t {apk}"));
        _output.Should().Contain("Installed com.example.game.");
    }

    [Fact]
    public async Task Deploy_MissingPackage_AsksToBuildFirst()
    {
        var tools = new ScriptedTools();

        var exitCode = await CreateDeployer(tools).DeployAsync(CreateRequest(CreateTarget()));

        exitCode.Should().Be(1);
        _errors.Should().ContainSingle().Which.Should().Contain("Game.apk").And.Contain("plasmabuild build Game --platform Android");
        tools.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Deploy_TargetWithoutPackaging_ExplainsHowToEnableIt()
    {
        var target = CreateTarget();
        target.Packaging.Enabled = false;

        var exitCode = await CreateDeployer(new ScriptedTools()).DeployAsync(CreateRequest(target));

        exitCode.Should().Be(1);
        _errors.Should().ContainSingle().Which.Should().Contain("not packaged for Android");
    }

    [Fact]
    public async Task Deploy_IncompatibleInstalledCopy_SuggestsUninstalling()
    {
        WriteFile("Binaries/Android_Development/Game.apk", "apk");
        var tools = new ScriptedTools
        {
            Respond = (_, arguments) => arguments.Contains("install")
                ? new AndroidToolResult(1, "Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: signatures do not match]")
                : null
        };

        var exitCode = await CreateDeployer(tools).DeployAsync(CreateRequest(CreateTarget()));

        exitCode.Should().Be(1);
        _errors.Should().Contain(error => error.Contains("adb uninstall com.example.game"));
    }

    [Fact]
    public async Task Deploy_AppBundle_InstallsDeviceApksBuiltWithBundletoolAndTheDebugKey()
    {
        var bundle = WriteFile("Binaries/Android_Shipping/Game.aab", "bundle");
        var bundletool = WriteFile("bundletool.jar", "jar");
        var target = CreateTarget(BuildConfiguration.Shipping);
        target.Packaging.ApplicationId = "com.studio.game";
        target.Packaging.Get<AndroidPackageSettings>().BundletoolPath = bundletool;
        var tools = new ScriptedTools
        {
            Respond = (tool, arguments) =>
            {
                if (Path.GetFileNameWithoutExtension(tool) == "keytool")
                {
                    File.WriteAllText(arguments[arguments.ToList().IndexOf("-keystore") + 1], "debug key");
                }

                return null;
            }
        };

        var exitCode = await CreateDeployer(tools).DeployAsync(CreateRequest(target, device: "device-1"));

        exitCode.Should().Be(0, string.Join(Environment.NewLine, _errors));
        var debugKeystore = Path.Combine(_root, "user-android", "debug.keystore");
        File.Exists(debugKeystore).Should().BeTrue();
        var apks = Path.Combine(_root, "Intermediate", "Android", "Game", "Game.apks");
        var java = tools.Calls.Where(call => Path.GetFileNameWithoutExtension(call.Tool) == "java").Select(call => call.Arguments).ToList();
        java.Should().HaveCount(2);
        java[0].Should().Be($"-jar {bundletool} build-apks --bundle={bundle} --output={apks} --overwrite --connected-device " +
            $"--adb={_adb} --device-id=device-1 --ks={debugKeystore} --ks-key-alias=androiddebugkey " +
            "--ks-pass=pass:android --key-pass=pass:android");
        java[1].Should().Be($"-jar {bundletool} install-apks --apks={apks} --adb={_adb} --device-id=device-1");
    }

    [Fact]
    public async Task Run_LaunchesTheActivityAndStreamsItsLogUntilTheAppExits()
    {
        WriteFile("Binaries/Android_Development/Game.apk", "apk");
        var pidChecks = 0;
        var tools = new ScriptedTools
        {
            Respond = (_, arguments) => arguments.Contains("pidof")
                ? ++pidChecks <= 2 ? new AndroidToolResult(0, "4242\n") : new AndroidToolResult(1, "")
                : null,
            LogLines = ["I/Game    (4242): Hello from the device"]
        };

        var exitCode = await CreateDeployer(tools).RunAsync(CreateRequest(CreateTarget()));

        exitCode.Should().Be(0, string.Join(Environment.NewLine, _errors));
        var adbCalls = tools.Calls.Select(call => call.Arguments).ToList();
        adbCalls.Should().ContainInOrder(
            $"install -r -t {Path.Combine(_root, "Binaries", "Android_Development", "Game.apk")}",
            "shell am start -S -W -n com.example.game/android.app.NativeActivity",
            "shell pidof -s com.example.game",
            "logcat --pid=4242");
        _output.Should().Contain("I/Game    (4242): Hello from the device").And.Contain("com.example.game exited.");
        tools.LogCancelled.Should().BeTrue();
    }

    [Fact]
    public async Task Run_PassesArgumentsAsAQuotedIntentExtra()
    {
        WriteFile("Binaries/Android_Development/Game.apk", "apk");
        var tools = new ScriptedTools
        {
            Respond = (_, arguments) => arguments.Contains("pidof") ? new AndroidToolResult(1, "") : null
        };
        var deployer = CreateDeployer(tools);

        await deployer.RunAsync(CreateRequest(CreateTarget(), arguments: ["-map", "Bob's Room"]));

        tools.Calls.Select(call => call.Arguments).Should().Contain(
            "shell am start -S -W -n com.example.game/android.app.NativeActivity --es arguments '-map Bob'\\''s Room'");
    }

    [Fact]
    public async Task Run_LaunchError_Fails()
    {
        WriteFile("Binaries/Android_Development/Game.apk", "apk");
        var tools = new ScriptedTools
        {
            Respond = (_, arguments) => arguments.Contains("start")
                ? new AndroidToolResult(0, "Error: Activity class {com.example.game/android.app.NativeActivity} does not exist.")
                : null
        };

        var exitCode = await CreateDeployer(tools).RunAsync(CreateRequest(CreateTarget()));

        exitCode.Should().Be(1);
        _errors.Should().ContainSingle().Which.Should().Contain("does not exist");
        tools.Calls.Should().NotContain(call => call.Arguments.Contains("pidof"));
    }

    [Fact]
    public async Task Run_AppThatNeverStarts_Fails()
    {
        WriteFile("Binaries/Android_Development/Game.apk", "apk");
        var tools = new ScriptedTools
        {
            Respond = (_, arguments) => arguments.Contains("pidof") ? new AndroidToolResult(1, "") : null
        };

        var exitCode = await CreateDeployer(tools).RunAsync(CreateRequest(CreateTarget()));

        exitCode.Should().Be(1);
        _errors.Should().ContainSingle().Which.Should().Contain("not running after launch");
        tools.Calls.Should().NotContain(call => call.Arguments.StartsWith("logcat", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_Cancelled_StopsTheApp()
    {
        WriteFile("Binaries/Android_Development/Game.apk", "apk");
        using var cancellation = new CancellationTokenSource();
        var tools = new ScriptedTools
        {
            Respond = (_, arguments) => arguments.Contains("pidof") ? new AndroidToolResult(0, "4242") : null,
            LogLines = ["I/Game    (4242): running"],
            OnLog = cancellation.Cancel
        };

        var exitCode = await CreateDeployer(tools).RunAsync(CreateRequest(CreateTarget()), cancellation.Token);

        exitCode.Should().Be(130);
        tools.Calls.Select(call => call.Arguments).Should().EndWith("shell am force-stop com.example.game");
    }

    [Theory]
    [InlineData("plain", "'plain'")]
    [InlineData("two words", "'two words'")]
    [InlineData("it's", "'it'\\''s'")]
    public void QuoteForDeviceShell_QuotesForAPosixShell(string value, string expected)
    {
        AndroidDeployer.QuoteForDeviceShell(value).Should().Be(expected);
    }

    private AndroidDeployer CreateDeployer(ScriptedTools tools) => new(tools, name => _environment.GetValueOrDefault(name))
    {
        PollInterval = TimeSpan.FromMilliseconds(1),
        StartTimeout = TimeSpan.FromMilliseconds(20)
    };

    private PlatformDeployRequest CreateRequest(
        AndroidPackagingTests.GameTarget target,
        string? device = null,
        IReadOnlyList<string>? arguments = null) => new()
    {
        Target = target,
        Context = target.BuildContext,
        Device = device,
        Arguments = arguments ?? [],
        Output = line => { lock (_output) _output.Add(line); },
        Error = line => { lock (_errors) _errors.Add(line); }
    };

    private AndroidPackagingTests.GameTarget CreateTarget(BuildConfiguration configuration = BuildConfiguration.Development)
    {
        var target = new AndroidPackagingTests.GameTarget(new BuildContext
        {
            Platform = TargetPlatform.Android,
            Architecture = TargetArchitecture.ARM64,
            Configuration = configuration,
            ProjectRoot = _root,
            IntermediateDirectory = Path.Combine(_root, "Intermediate"),
            OutputDirectory = Path.Combine(_root, "Binaries", $"Android_{configuration}")
        })
        {
            Type = TargetType.SharedLibrary
        };
        target.Packaging.Get<AndroidPackageSettings>();
        return target;
    }

    private string WriteFile(string relativePath, string content)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>
    /// Records tool runs (arguments joined with spaces) and answers them from a script; <c>logcat</c> streams
    /// <see cref="LogLines"/> and then waits to be cancelled, like the real one.
    /// </summary>
    private sealed class ScriptedTools : IAndroidToolRunner
    {
        private readonly List<(string Tool, string Arguments)> _calls = [];

        public Func<string, IReadOnlyList<string>, AndroidToolResult?> Respond { get; init; } = (_, _) => null;
        public IReadOnlyList<string> LogLines { get; init; } = [];
        public Action? OnLog { get; init; }
        public bool LogCancelled { get; private set; }

        public IReadOnlyList<(string Tool, string Arguments)> Calls
        {
            get
            {
                lock (_calls) return _calls.ToList();
            }
        }

        public async Task<AndroidToolResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            IReadOnlyDictionary<string, string>? environment = null,
            Action<string>? onLine = null,
            CancellationToken ct = default)
        {
            lock (_calls) _calls.Add((executable, string.Join(' ', arguments)));
            if (Respond(executable, arguments) is { } response)
            {
                return response;
            }

            if (arguments.Contains("logcat"))
            {
                foreach (var line in LogLines)
                {
                    onLine?.Invoke(line);
                }

                OnLog?.Invoke();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    LogCancelled = true;
                    throw;
                }
            }

            return arguments.Contains("start")
                ? new AndroidToolResult(0, "Starting: Intent { cmp=com.example.game/android.app.NativeActivity }\nStatus: ok")
                : new AndroidToolResult(0, arguments.Contains("install") ? "Performing Streamed Install\nSuccess" : "");
        }
    }
}
