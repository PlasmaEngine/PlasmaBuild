// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using System.Runtime.InteropServices;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Platforms.Apple;

/// <summary>
/// Detects the macOS SDK and Apple Clang through <c>xcrun</c>. The Command Line Tools are enough;
/// a full Xcode installation is not required.
/// </summary>
public sealed class MacSDK : IPlatformSDK
{
    /// <summary>
    /// Oldest macOS release the produced binaries run on (<c>MACOSX_DEPLOYMENT_TARGET</c> overrides it).
    /// </summary>
    public const string DefaultDeploymentTarget = "13.3";

    public TargetPlatform Platform => TargetPlatform.Mac;
    public string Name => "Apple Clang (macOS SDK)";

    public bool IsAvailable => RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

    /// <summary>
    /// Why the last <see cref="Detect"/> failed, from xcrun's error output (for example an unaccepted Xcode
    /// license), or null.
    /// </summary>
    public static string? LastError { get; private set; }

    public IReadOnlyList<TargetArchitecture> SupportedArchitectures =>
        [TargetArchitecture.ARM64, TargetArchitecture.X64];

    public SDKInfo? Detect()
    {
        if (!IsAvailable) return null;

        LastError = null;
        var sdkPath = RunXcrun("--sdk macosx --show-sdk-path");
        var compiler = RunXcrun("--sdk macosx --find clang++");
        if (string.IsNullOrEmpty(sdkPath) || string.IsNullOrEmpty(compiler) || !File.Exists(compiler))
            return null;

        var archiver = RunXcrun("--sdk macosx --find ar");
        var libtool = RunXcrun("--sdk macosx --find libtool");
        var dsymutil = RunXcrun("--sdk macosx --find dsymutil");
        var deploymentTarget = Environment.GetEnvironmentVariable("MACOSX_DEPLOYMENT_TARGET");

        return new SDKInfo
        {
            Version = RunXcrun("--sdk macosx --show-sdk-version") ?? "unknown",
            InstallPath = Path.GetDirectoryName(compiler)!,
            AdditionalPaths = new Dictionary<string, string>
            {
                ["ClangPath"] = compiler,
                ["ArPath"] = string.IsNullOrEmpty(archiver) ? "ar" : archiver,
                ["LibtoolPath"] = string.IsNullOrEmpty(libtool) ? "libtool" : libtool,
                ["DsymutilPath"] = string.IsNullOrEmpty(dsymutil) ? "dsymutil" : dsymutil,
                ["Sysroot"] = sdkPath,
                ["DeploymentTarget"] = string.IsNullOrWhiteSpace(deploymentTarget) ? DefaultDeploymentTarget : deploymentTarget.Trim()
            }
        };
    }

    public IToolchain CreateToolchain(TargetArchitecture architecture, SDKInfo sdkInfo) =>
        new MacToolchain(sdkInfo, architecture);

    private static string? RunXcrun(string arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "xcrun",
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            if (process == null) return null;

            var output = process.StandardOutput.ReadToEnd().Trim();
            var error = process.StandardError.ReadToEnd().Trim();
            process.WaitForExit();
            if (process.ExitCode == 0 && output.Length > 0) return output;

            LastError ??= error.Length > 0 ? error : $"xcrun {arguments} failed with exit code {process.ExitCode}.";
            return null;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }
}
