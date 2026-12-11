// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Globalization;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Platforms.Android;

/// <summary>
/// Installs packaged Android targets with adb and runs them. <c>deploy</c> installs the target's APK; an App
/// Bundle is first turned into APKs for the device with bundletool. <c>run</c> also launches the target's
/// activity and streams the app's log until the app exits.
/// </summary>
/// <remarks>
/// The package is the one <see cref="AndroidPackager"/> builds, so build the target before deploying it. Device
/// APKs made from an App Bundle are signed with the debug key; uninstall a copy signed with another key first.
/// Run arguments reach the app as the string intent extra <c>arguments</c>, joined with spaces. Android does not
/// report app exit codes, so <c>run</c> returns 0 once the app exits.
/// </remarks>
public sealed class AndroidDeployer : IPlatformDeployer
{
    /// <summary>
    /// Name of the string intent extra that carries run arguments.
    /// </summary>
    public const string ArgumentsExtra = "arguments";

    private readonly IAndroidToolRunner _runner;
    private readonly Func<string, string?> _getEnvironment;

    public AndroidDeployer()
        : this(new AndroidProcessRunner(), Environment.GetEnvironmentVariable)
    {
    }

    /// <param name="runner">Runs adb, Java and the JDK tools.</param>
    /// <param name="getEnvironment">Reads environment variables (SDK and JDK locations, package overrides).</param>
    public AndroidDeployer(IAndroidToolRunner runner, Func<string, string?> getEnvironment)
    {
        _runner = runner;
        _getEnvironment = getEnvironment;
    }

    /// <summary>
    /// How often <c>run</c> checks whether the app is still running.
    /// </summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long <c>run</c> waits for the app's process after launching it.
    /// </summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    public TargetPlatform Platform => TargetPlatform.Android;

    /// <inheritdoc />
    public async Task<int> DeployAsync(PlatformDeployRequest request, CancellationToken ct = default)
    {
        var session = CreateSession(request);
        return session != null && await InstallAsync(session, ct) ? 0 : 1;
    }

    /// <inheritdoc />
    public async Task<int> RunAsync(PlatformDeployRequest request, CancellationToken ct = default)
    {
        var session = CreateSession(request);
        if (session == null || !await InstallAsync(session, ct))
        {
            return 1;
        }

        var options = session.Options;
        var component = $"{options.PackageName}/{options.ActivityName}";
        var start = new List<string> { "shell", "am", "start", "-S", "-W", "-n", component };
        if (request.Arguments.Count > 0)
        {
            start.AddRange(["--es", ArgumentsExtra, QuoteForDeviceShell(string.Join(' ', request.Arguments))]);
        }

        request.Output($"Launching {component}");
        var launch = await RunAdbAsync(session, start, ct);
        if (launch.ExitCode != 0 || launch.Output.Contains("Error:", StringComparison.Ordinal))
        {
            request.Error($"Could not launch {component}:{Environment.NewLine}{launch.Output.TrimEnd()}");
            return 1;
        }

        var pid = await WaitForProcessAsync(session, ct);
        if (pid == null)
        {
            request.Error($"{options.PackageName} is not running after launch; it may have crashed. Check its log with " +
                "adb logcat.");
            return 1;
        }

        request.Output($"{options.PackageName} is running (pid {pid}). Streaming its log until it exits.");
        using var stopLog = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var log = StreamLogAsync(session, pid, stopLog.Token);
        var monitor = WaitForExitAsync(session, pid, stopLog.Token);
        Task finished;
        try
        {
            finished = await Task.WhenAny(log, monitor);
        }
        finally
        {
            await stopLog.CancelAsync();
            await IgnoreCancellationAsync(log);
            await IgnoreCancellationAsync(monitor);
        }

        if (ct.IsCancellationRequested)
        {
            // run owns the app's lifetime, like a desktop process, so stopping the command stops the app.
            await RunAdbAsync(session, ["shell", "am", "force-stop", options.PackageName], CancellationToken.None);
            request.Output($"Stopped {options.PackageName}.");
            return 130;
        }

        request.Output(finished == monitor
            ? $"{options.PackageName} exited."
            : $"The log stream of {options.PackageName} ended (was the device disconnected?).");
        return 0;
    }

    private Session? CreateSession(PlatformDeployRequest request)
    {
        if (!AndroidPackager.IsPackaged(request.Target))
        {
            request.Error($"Target '{request.Target.Name}' is not packaged for Android, so there is nothing to install. " +
                "Enable packaging in its rules, for example with Packaging.Get<AndroidPackageSettings>(), and build it.");
            return null;
        }

        var options = AndroidPackageOptions.Resolve(request.Target, request.Context, _getEnvironment);
        if (!File.Exists(options.PackagePath))
        {
            request.Error($"The package '{options.PackagePath}' does not exist. Build the target first: plasmabuild build " +
                $"{request.Target.Name} --platform Android --configuration {request.Context.Configuration}");
            return null;
        }

        var sdkRoot = AndroidSdkTools.FindSdkRoot(_getEnvironment);
        if (sdkRoot == null)
        {
            request.Error("No Android SDK was found for adb. Set ANDROID_HOME to the Android SDK, or install Android Studio.");
            return null;
        }

        try
        {
            return new Session(request, options, AndroidSdkTools.FindAdb(sdkRoot));
        }
        catch (AndroidToolNotFoundException exception)
        {
            request.Error(exception.Message);
            return null;
        }
    }

    private async Task<bool> InstallAsync(Session session, CancellationToken ct)
    {
        var options = session.Options;
        var request = session.Request;
        request.Output($"Installing {options.PackagePath} on {request.Device ?? "the connected device"}");
        try
        {
            var installed = options.Format == AndroidPackageFormat.AppBundle
                ? await InstallAppBundleAsync(session, ct)
                : await InstallApkAsync(session, ct);
            if (installed)
            {
                request.Output($"Installed {options.PackageName}.");
            }

            return installed;
        }
        catch (Exception exception) when (exception is AndroidToolNotFoundException or IOException or
            InvalidDataException or InvalidOperationException or HttpRequestException)
        {
            request.Error(exception.Message);
            return false;
        }
    }

    private async Task<bool> InstallApkAsync(Session session, CancellationToken ct)
    {
        var result = await RunAdbAsync(session, ["install", "-r", "-t", session.Options.PackagePath], ct, session.Request.Output);
        return CheckInstall(session, result, "adb install");
    }

    private async Task<bool> InstallAppBundleAsync(Session session, CancellationToken ct)
    {
        var options = session.Options;
        var request = session.Request;
        var jdk = AndroidJdk.Discover(_getEnvironment);
        var bundletool = await AndroidBundletool.EnsureAsync(options.BundletoolPath, request.Output, ct);
        var environment = new Dictionary<string, string> { ["JAVA_HOME"] = jdk.Root };

        var debugKey = AndroidSigningKey.Debug(_getEnvironment);
        var keystoreReady = await debugKey.EnsureDebugKeystoreAsync(async arguments =>
        {
            var keytool = await _runner.RunAsync(jdk.Keytool, arguments, options.ProjectRoot, environment, ct: ct);
            if (keytool.ExitCode != 0)
            {
                request.Error(keytool.Output.TrimEnd());
            }

            return keytool.ExitCode == 0;
        });
        if (!keystoreReady)
        {
            request.Error($"Could not create the debug keystore {debugKey.KeystorePath}.");
            return false;
        }

        // The debug key's password is public, so it can be on the command line.
        Directory.CreateDirectory(options.StagingDirectory);
        var apks = Path.Combine(options.StagingDirectory, Path.GetFileNameWithoutExtension(options.PackagePath) + ".apks");
        var device = request.Device == null ? [] : new[] { $"--device-id={request.Device}" };
        string[] buildApks =
        [
            "-jar", bundletool, "build-apks", $"--bundle={options.PackagePath}", $"--output={apks}", "--overwrite",
            "--connected-device", $"--adb={session.Adb}", .. device,
            $"--ks={debugKey.KeystorePath}", $"--ks-key-alias={AndroidSigningKey.DebugKeyAlias}",
            $"--ks-pass=pass:{AndroidSigningKey.DebugKeyPassword}", $"--key-pass=pass:{AndroidSigningKey.DebugKeyPassword}"
        ];
        var built = await _runner.RunAsync(jdk.Java, buildApks, options.ProjectRoot, environment, request.Output, ct);
        if (built.ExitCode != 0)
        {
            request.Error($"bundletool build-apks exited with code {built.ExitCode}.");
            return false;
        }

        string[] installApks = ["-jar", bundletool, "install-apks", $"--apks={apks}", $"--adb={session.Adb}", .. device];
        var installed = await _runner.RunAsync(jdk.Java, installApks, options.ProjectRoot, environment, request.Output, ct);
        return CheckInstall(session, installed, "bundletool install-apks");
    }

    private static bool CheckInstall(Session session, AndroidToolResult result, string tool)
    {
        if (result.ExitCode == 0 && !result.Output.Contains("Failure", StringComparison.Ordinal))
        {
            return true;
        }

        session.Request.Error($"{tool} failed with exit code {result.ExitCode}.");
        if (result.Output.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE", StringComparison.Ordinal) ||
            result.Output.Contains("INSTALL_FAILED_VERSION_DOWNGRADE", StringComparison.Ordinal))
        {
            session.Request.Error($"The device has a copy of {session.Options.PackageName} that cannot be updated in place. " +
                $"Uninstall it first: adb uninstall {session.Options.PackageName}");
        }

        return false;
    }

    private async Task<string?> WaitForProcessAsync(Session session, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + StartTimeout;
        while (true)
        {
            if (await GetProcessIdAsync(session, ct) is { } pid)
            {
                return pid;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return null;
            }

            await Task.Delay(PollInterval, ct);
        }
    }

    private async Task WaitForExitAsync(Session session, string pid, CancellationToken ct)
    {
        while (await GetProcessIdAsync(session, ct) == pid)
        {
            await Task.Delay(PollInterval, ct);
        }
    }

    private async Task<string?> GetProcessIdAsync(Session session, CancellationToken ct)
    {
        var result = await RunAdbAsync(session, ["shell", "pidof", "-s", session.Options.PackageName], ct);
        var pid = result.Output.Trim();
        return result.ExitCode == 0 && int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out _) ? pid : null;
    }

    private Task StreamLogAsync(Session session, string pid, CancellationToken ct) =>
        RunAdbAsync(session, ["logcat", $"--pid={pid}"], ct, session.Request.Output);

    private Task<AndroidToolResult> RunAdbAsync(
        Session session,
        IReadOnlyList<string> arguments,
        CancellationToken ct,
        Action<string>? onLine = null)
    {
        var device = session.Request.Device;
        IReadOnlyList<string> adbArguments = device == null ? arguments : ["-s", device, .. arguments];
        return _runner.RunAsync(session.Adb, adbArguments, session.Options.ProjectRoot, onLine: onLine, ct: ct);
    }

    private static async Task IgnoreCancellationAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// Quotes a value for the device's shell, which runs <c>adb shell</c> commands.
    /// </summary>
    public static string QuoteForDeviceShell(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private sealed record Session(PlatformDeployRequest Request, AndroidPackageOptions Options, string Adb);
}
