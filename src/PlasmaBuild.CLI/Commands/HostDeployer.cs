// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.CommandLine.Parsing;
using System.Diagnostics;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Settings of <c>run</c> and <c>deploy</c> for the built-in host deployer.
/// </summary>
/// <param name="WorkingDirectory">Working directory of the launched application (<c>run</c>).</param>
/// <param name="OutputDirectory">Destination folder (<c>deploy</c>).</param>
/// <param name="Monolithic">Use the monolithic build's output folder.</param>
internal sealed record HostDeploySettings(string? WorkingDirectory = null, string? OutputDirectory = null, bool Monolithic = false)
{
    /// <summary>
    /// Name of the output folder the build wrote, <c>&lt;Platform&gt;[_&lt;Architecture&gt;]_&lt;Configuration&gt;[_Monolithic]</c>;
    /// the architecture is named only when it is not the platform's default.
    /// </summary>
    public string GetOutputFolder(TargetPlatform platform, TargetArchitecture architecture, BuildConfiguration configuration)
    {
        var folder = BuildFolders.GetFolderName(platform, architecture, configuration);
        return Monolithic ? $"{folder}_Monolithic" : folder;
    }
}

/// <summary>
/// The <c>run</c> and <c>deploy</c> options that configure <see cref="HostDeploySettings"/>.
/// </summary>
internal sealed class HostDeployOptions
{
    private readonly Option<string?>? _workingDirectory;
    private readonly Option<string?>? _output;
    private readonly Option<bool> _monolithic = new("--monolithic", "Use the monolithic build (<platform>_<config>_Monolithic)");

    private HostDeployOptions(bool run)
    {
        if (run)
        {
            _workingDirectory = new Option<string?>(
                "--working-directory",
                "Working directory of the application on the host platform (default: the current directory)");
        }
        else
        {
            _output = new Option<string?>(
                ["--output", "-o"],
                "Folder to copy the executable and its runtime files to (host and WebAssembly platforms)");
        }
    }

    public static HostDeployOptions AddTo(Command command, bool run)
    {
        var options = new HostDeployOptions(run);
        if (options._workingDirectory != null) command.AddOption(options._workingDirectory);
        if (options._output != null) command.AddOption(options._output);
        command.AddOption(options._monolithic);
        return options;
    }

    public HostDeploySettings Read(ParseResult parse) => new(
        _workingDirectory == null ? null : parse.GetValueForOption(_workingDirectory),
        _output == null ? null : parse.GetValueForOption(_output),
        parse.GetValueForOption(_monolithic));

    /// <summary>
    /// Everything after <c>--</c> belongs to the application. The parser binds the first of those tokens to the
    /// optional target argument when no target precedes <c>--</c>; this gives it back to the application.
    /// </summary>
    public static (string? Target, IReadOnlyList<string> Arguments) SplitApplicationArguments(
        ParseResult parse,
        string? target,
        IReadOnlyList<string> arguments)
    {
        var tokens = parse.Tokens;
        var separator = -1;
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type == TokenType.DoubleDash)
            {
                separator = i;
                break;
            }
        }

        if (separator < 0)
        {
            return (target, arguments);
        }

        var applicationArguments = tokens.Skip(separator + 1).Select(token => token.Value).ToList();
        var targetFollowsSeparator = target != null &&
            applicationArguments.Count == arguments.Count + 1 &&
            applicationArguments[0] == target;
        return (targetFollowsSeparator ? null : target, applicationArguments);
    }
}

/// <summary>
/// Built-in deployer for the platform PlasmaBuild runs on (Windows, Linux, FreeBSD or Mac): <c>run</c> launches the
/// built executable in place, and <c>deploy</c> copies it with its runtime files to an output folder. Platform
/// plugins still take precedence for their platforms.
/// </summary>
internal sealed class HostDeployer : IPlatformDeployer
{
    private readonly string? _workingDirectory;
    private readonly string? _outputDirectory;

    private HostDeployer(TargetPlatform platform, string? workingDirectory, string? outputDirectory)
    {
        Platform = platform;
        _workingDirectory = workingDirectory;
        _outputDirectory = outputDirectory;
    }

    public TargetPlatform Platform { get; }

    /// <summary>
    /// A deployer for <paramref name="platform"/> when it is the host platform; otherwise null.
    /// </summary>
    /// <param name="platform">The platform to deploy to.</param>
    /// <param name="workingDirectory">Working directory for <c>run</c> (default: the current directory).</param>
    /// <param name="outputDirectory">Destination folder for <c>deploy</c>.</param>
    public static HostDeployer? TryCreate(TargetPlatform platform, string? workingDirectory, string? outputDirectory) =>
        platform == PlatformFactory.GetHostPlatform() && platform != TargetPlatform.Unknown
            ? new HostDeployer(platform, workingDirectory, outputDirectory)
            : null;

    /// <summary>
    /// Path of the target's executable for the host platform.
    /// </summary>
    public static string GetExecutablePath(PlatformDeployRequest request) =>
        Path.GetFullPath(Path.Combine(request.OutputDirectory, request.OutputName + (OperatingSystem.IsWindows() ? ".exe" : "")));

    public Task<int> DeployAsync(PlatformDeployRequest request, CancellationToken ct = default)
    {
        if (_outputDirectory == null)
        {
            request.Error($"error PB3010: Deploying to {Platform} copies the build to a folder: pass --output <dir>.");
            return Task.FromResult(1);
        }

        if (!TryGetExecutable(request, out var executable))
        {
            return Task.FromResult(1);
        }

        var destination = Path.GetFullPath(_outputDirectory);
        var files = GetDeploymentFiles(request, executable);
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var relative = GetDeploymentPath(request.OutputDirectory, file);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
            request.Output($"  {relative}");
        }

        request.Output($"Deployed {files.Count} file(s) to {destination}");
        return Task.FromResult(0);
    }

    public async Task<int> RunAsync(PlatformDeployRequest request, CancellationToken ct = default)
    {
        if (!TryGetExecutable(request, out var executable))
        {
            return 1;
        }

        var workingDirectory = Path.GetFullPath(_workingDirectory ?? Environment.CurrentDirectory);
        if (!Directory.Exists(workingDirectory))
        {
            request.Error($"error PB3011: Working directory '{workingDirectory}' does not exist.");
            return 1;
        }

        // The application shares this console: it reads input and writes output directly, colours included.
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false
        };
        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start '{executable}'.");
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return process.ExitCode;
    }

    /// <summary>
    /// The executable, the shared libraries next to it, executables of its runtime targets, and post-build
    /// outputs (for example copied runtime data) inside the output folder.
    /// </summary>
    internal static IReadOnlyList<string> GetDeploymentFiles(PlatformDeployRequest request, string executable)
    {
        var outputDirectory = Path.GetFullPath(request.OutputDirectory);
        var executableExtension = OperatingSystem.IsWindows() ? ".exe" : "";
        var files = new List<string> { executable };
        if (Directory.Exists(outputDirectory))
        {
            files.AddRange(Directory.EnumerateFiles(outputDirectory).Where(IsSharedLibrary).Order(StringComparer.Ordinal));
        }

        files.AddRange(request.Target.RuntimeTargets
            .Select(name => Path.Combine(outputDirectory, name + executableExtension))
            .Where(File.Exists));
        files.AddRange(request.Target.PostBuildSteps
            .SelectMany(step => step.Outputs)
            .Select(path => Path.GetFullPath(path, request.Context.ProjectRoot))
            .Where(path => File.Exists(path) && IsUnder(outputDirectory, path)));
        return files.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToList();
    }

    private static bool TryGetExecutable(PlatformDeployRequest request, out string executable)
    {
        executable = GetExecutablePath(request);
        if (request.Target.Type != TargetType.Executable)
        {
            request.Error($"error PB3012: Target '{request.Target.Name}' is a {request.Target.Type}, not an executable.");
            return false;
        }

        if (!File.Exists(executable))
        {
            request.Error($"error PB3013: '{executable}' does not exist. Build the target first: plasmabuild build {request.Target.Name} -c {request.Context.Configuration}");
            return false;
        }

        return true;
    }

    private static bool IsSharedLibrary(string path)
    {
        var name = Path.GetFileName(path);
        return OperatingSystem.IsWindows() ? name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            : OperatingSystem.IsMacOS() ? name.EndsWith(".dylib", StringComparison.Ordinal)
            : name.EndsWith(".so", StringComparison.Ordinal) || name.Contains(".so.", StringComparison.Ordinal);
    }

    private static string GetDeploymentPath(string outputDirectory, string file) =>
        IsUnder(Path.GetFullPath(outputDirectory), file) ? Path.GetRelativePath(outputDirectory, file) : Path.GetFileName(file);

    private static bool IsUnder(string directory, string path)
    {
        var relative = Path.GetRelativePath(directory, path);
        return !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }
}
