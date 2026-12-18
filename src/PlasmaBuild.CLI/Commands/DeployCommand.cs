// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms;
using Spectre.Console;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Provides the `deploy` and `run` commands, which deploy a built target to a device and optionally run it.
/// Platform plugins supply the device support through <see cref="IPlatformDeployer"/>.
/// </summary>
public static class DeployCommand
{
    public static Command Create() => CreateCommand(
        "deploy",
        "Deploy a built target to a device",
        run: false);

    /// <summary>
    /// Creates the `run` command: deploy, launch, stream output and return the application's exit code.
    /// </summary>
    public static Command CreateRun() => CreateCommand(
        "run",
        "Deploy a built target to a device and run it",
        run: true);

    private static Command CreateCommand(string name, string description, bool run)
    {
        var command = new Command(name, description);

        var targetArgument = new Argument<string?>(
            "target",
            () => null,
            "The target to deploy (default: the target in the current directory)");

        var platformOption = new Option<string?>(
            ["--platform", "-p"],
            "Target platform (default: host platform)");

        var configOption = new Option<string>(
            ["--configuration", "-c"],
            () => "Development",
            "Build configuration to deploy");

        var archOption = new Option<string?>(
            ["--arch", "-a"],
            "Target architecture (default: the platform's default)");

        var deviceOption = new Option<string?>(
            ["--device", "-d"],
            "Device name or address (default: the platform's default device; WebAssembly: browser, serve or node)");

        var diagnosticsFormatOption = new Option<string>(
            "--diagnostics-format",
            () => "console",
            "Diagnostics output format (console, visualstudio)");

        var applicationArguments = new Argument<string[]>(
            "args",
            () => [],
            "Arguments passed to the application (after --)")
        {
            Arity = ArgumentArity.ZeroOrMore
        };

        command.AddArgument(targetArgument);
        command.AddOption(platformOption);
        command.AddOption(configOption);
        command.AddOption(archOption);
        command.AddOption(deviceOption);
        command.AddOption(diagnosticsFormatOption);
        var hostOptions = HostDeployOptions.AddTo(command, run);
        if (run)
        {
            command.AddArgument(applicationArguments);
        }

        command.SetHandler(async context =>
        {
            var parse = context.ParseResult;
            var (target, arguments) = HostDeployOptions.SplitApplicationArguments(
                parse,
                parse.GetValueForArgument(targetArgument),
                run ? parse.GetValueForArgument(applicationArguments) : []);
            context.ExitCode = await ExecuteAsync(
                target,
                parse.GetValueForOption(platformOption),
                parse.GetValueForOption(configOption) ?? "Development",
                parse.GetValueForOption(archOption),
                parse.GetValueForOption(deviceOption),
                run ? arguments : [],
                parse.GetValueForOption(diagnosticsFormatOption) ?? "console",
                run,
                context.GetCancellationToken(),
                hostOptions.Read(parse));
        });

        return command;
    }

    internal static async Task<int> ExecuteAsync(
        string? target,
        string? platform,
        string configuration,
        string? arch,
        string? device,
        IReadOnlyList<string> arguments,
        string diagnosticsFormat,
        bool run,
        CancellationToken ct,
        HostDeploySettings? host = null)
    {
        host ??= new HostDeploySettings();
        var useVisualStudioDiagnostics = string.Equals(diagnosticsFormat, "visualstudio", StringComparison.OrdinalIgnoreCase);

        if (!PlatformArguments.TryParsePlatform(platform, out var targetPlatform, out var platformError))
        {
            WriteError("PB3001", platformError, useVisualStudioDiagnostics);
            return 1;
        }

        var deployer = PlatformFactory.GetDeployer(targetPlatform)
            ?? HostDeployer.TryCreate(targetPlatform, host.WorkingDirectory, host.OutputDirectory);
        if (deployer == null)
        {
            WriteError("PB3004", $"Platform '{targetPlatform}' does not support deployment.", useVisualStudioDiagnostics);
            return 1;
        }

        if (!PlatformArguments.TryParseArchitecture(arch, targetPlatform, out var targetArchitecture, out var architectureError))
        {
            WriteError("PB3005", architectureError, useVisualStudioDiagnostics);
            return 1;
        }

        if (!PlatformArguments.TryParseConfiguration(configuration, out var buildConfiguration, out var configurationError))
        {
            WriteError("PB3006", configurationError, useVisualStudioDiagnostics);
            return 1;
        }

        var workingDirectory = Environment.CurrentDirectory;
        var targetFile = TargetFileResolver.ResolveTargetFile(target, workingDirectory);
        if (targetFile == null)
        {
            var message = string.IsNullOrEmpty(target)
                ? "No target file found. Create a .target.cs file or specify a target."
                : $"Target '{target}' not found.";
            WriteError("PB3007", message, useVisualStudioDiagnostics);
            return 1;
        }

        var context = new BuildContext
        {
            Platform = targetPlatform,
            Architecture = targetArchitecture,
            Configuration = buildConfiguration,
            ProjectRoot = workingDirectory,
            IntermediateDirectory = Path.Combine(workingDirectory, "Intermediate", host.GetOutputFolder(targetPlatform, targetArchitecture, buildConfiguration)),
            OutputDirectory = Path.Combine(workingDirectory, "Binaries", host.GetOutputFolder(targetPlatform, targetArchitecture, buildConfiguration)),
            LinkType = host.Monolithic ? LinkType.Monolithic : PlatformRegistry.Get(targetPlatform)?.DefaultLinkType ?? LinkType.Default
        };

        TargetRules? targetRules;
        try
        {
            var compiledRules = await new RuleCompiler(Path.Combine(workingDirectory, "Intermediate", "RuleCache"))
                .CompileRulesAsync(workingDirectory, ct);
            targetRules = TargetFileResolver.SelectTarget(compiledRules.CreateTargetRules(context), target, targetFile);
        }
        catch (Exception exception) when (exception is RuleCompilationException or RuleInstantiationException or InvalidOperationException)
        {
            WriteError("PB3008", $"Error compiling rules: {exception.Message}", useVisualStudioDiagnostics);
            return 1;
        }

        if (targetRules == null)
        {
            var message = string.IsNullOrEmpty(target)
                ? "No target found."
                : $"Target '{target}' not found.";
            WriteError("PB3009", message, useVisualStudioDiagnostics);
            return 1;
        }

        var request = new PlatformDeployRequest
        {
            Target = targetRules,
            Context = context,
            Device = device,
            Arguments = arguments,
            DestinationDirectory = host.OutputDirectory == null ? null : Path.GetFullPath(host.OutputDirectory, workingDirectory),
            Output = line => Console.WriteLine(line),
            Error = line => Console.Error.WriteLine(line)
        };

        var action = run ? "Running" : "Deploying";
        Console.WriteLine($"PlasmaBuild: {action} {targetRules.Name} {buildConfiguration} on {targetPlatform}{(device == null ? "" : $" ({device})")}");
        return run
            ? await deployer.RunAsync(request, ct)
            : await deployer.DeployAsync(request, ct);
    }

    private static void WriteError(string code, string message, bool useVisualStudioDiagnostics)
    {
        if (useVisualStudioDiagnostics)
        {
            Console.Error.WriteLine($"PlasmaBuild: error {code}: {message}");
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {message.EscapeMarkup()}");
        }
    }
}
