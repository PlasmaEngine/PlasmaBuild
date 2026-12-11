// Sample PlasmaBuild platform plugin: deploy and run.

using System.Diagnostics;
using System.IO.Compression;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;

namespace SamplePlatformPlugin;

/// <summary>
/// <c>plasmabuild deploy</c> installs the package on the "device", a folder: <c>--device &lt;folder&gt;</c>, the
/// <c>SAMPLE_DEVICE_ROOT</c> environment variable, or <c>Saved/SampleDevice</c> in the project.
/// <c>plasmabuild run</c> installs it and runs the executable there, streaming its output and returning its exit
/// code.
/// </summary>
public sealed class SampleDeviceDeployer : IPlatformDeployer
{
    /// <summary>
    /// Environment variable with the default device folder.
    /// </summary>
    public const string DeviceRootVariable = "SAMPLE_DEVICE_ROOT";

    /// <inheritdoc />
    public TargetPlatform Platform => SampleDevicePlugin.Platform;

    /// <inheritdoc />
    public Task<int> DeployAsync(PlatformDeployRequest request, CancellationToken ct = default) =>
        Task.FromResult(Install(request) == null ? 1 : 0);

    /// <inheritdoc />
    public async Task<int> RunAsync(PlatformDeployRequest request, CancellationToken ct = default)
    {
        var installDirectory = Install(request);
        if (installDirectory == null)
        {
            return 1;
        }

        var executable = Path.Combine(installDirectory, request.OutputName + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = installDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null) request.Output(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null) request.Error(e.Data);
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        process.WaitForExit();
        return process.ExitCode;
    }

    private static string? Install(PlatformDeployRequest request)
    {
        var packageDirectory = Path.GetFullPath(
            request.Target.Packaging.OutputDirectory ?? request.OutputDirectory, request.Context.ProjectRoot);
        var package = SampleDevicePackager.GetPackagePath(packageDirectory, request.OutputName);
        if (!File.Exists(package))
        {
            request.Error($"'{package}' does not exist. Build the target for SampleDevice first.");
            return null;
        }

        var device = request.Device ?? Environment.GetEnvironmentVariable(DeviceRootVariable) ??
            Path.Combine(request.Context.ProjectRoot, "Saved", "SampleDevice");
        var installDirectory = Path.GetFullPath(Path.Combine(device, request.OutputName));
        if (Directory.Exists(installDirectory))
        {
            Directory.Delete(installDirectory, recursive: true);
        }

        ZipFile.ExtractToDirectory(package, installDirectory);
        request.Output($"Installed {Path.GetFileName(package)} in {installDirectory}");
        return installDirectory;
    }
}
