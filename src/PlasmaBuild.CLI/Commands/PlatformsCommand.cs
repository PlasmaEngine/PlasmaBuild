// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.IO.Compression;
using System.Text.Json;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Platforms;
using Spectre.Console;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Provides the `platforms` command for listing platforms and installing platform plugins.
/// </summary>
public static class PlatformsCommand
{
    public static Command Create()
    {
        var command = new Command("platforms", "List target platforms and manage platform plugins");
        command.AddCommand(CreateListCommand());
        command.AddCommand(CreateInstallCommand());
        return command;
    }

    private static Command CreateListCommand()
    {
        var jsonOption = new Option<bool>("--json", "Write the platforms as JSON for tools such as the Workbench");
        var command = new Command("list", "List registered platforms, their plugins and SDK status") { jsonOption };
        command.SetHandler(json =>
        {
            if (json)
            {
                WriteListJson(
                    Console.Out,
                    PlatformRegistry.Platforms,
                    GetSdkStatus,
                    PlatformPluginLoader.GetDefaultSearchPaths(Environment.CurrentDirectory));
                return;
            }

            var table = new Table().Border(TableBorder.Rounded);
            table.AddColumn("Platform");
            table.AddColumn("Source");
            table.AddColumn("Architectures");
            table.AddColumn("SDK");

            foreach (var descriptor in PlatformRegistry.Platforms)
            {
                var plugin = descriptor.PluginId == null
                    ? null
                    : PlatformRegistry.Plugins.FirstOrDefault(p => p.Manifest.Id == descriptor.PluginId);
                var source = plugin == null
                    ? "built-in"
                    : $"{plugin.Manifest.Id} {plugin.Manifest.Version}";

                table.AddRow(
                    descriptor.GetDisplayName() == descriptor.Platform.Name
                        ? descriptor.Platform.Name.EscapeMarkup()
                        : $"{descriptor.Platform.Name} ({descriptor.GetDisplayName()})".EscapeMarkup(),
                    source.EscapeMarkup(),
                    string.Join(", ", descriptor.SupportedArchitectures),
                    DescribeSdk(descriptor));
            }

            AnsiConsole.Write(table);

            var searchPaths = PlatformPluginLoader.GetDefaultSearchPaths(Environment.CurrentDirectory);
            AnsiConsole.MarkupLine("\n[dim]Plugin search paths:[/]");
            foreach (var path in searchPaths)
            {
                AnsiConsole.MarkupLine($"[dim]  {path.EscapeMarkup()}{(Directory.Exists(path) ? "" : " (missing)")}[/]");
            }
        }, jsonOption);
        return command;
    }

    /// <summary>
    /// SDK state of a platform on this machine. <see cref="Status"/> is <c>found</c>, <c>notFound</c>,
    /// <c>unavailable</c> (the SDK cannot run on this host), <c>none</c> (no SDK is registered) or <c>error</c>.
    /// </summary>
    internal sealed record SdkStatus(string Status, string? Version = null, string? InstallPath = null, string? Message = null);

    /// <summary>
    /// Writes <c>platforms list --json</c>: every registered platform with its source, architectures, groups and
    /// SDK state, and the plugin search paths.
    /// </summary>
    internal static void WriteListJson(
        TextWriter writer,
        IEnumerable<PlatformDescriptor> descriptors,
        Func<PlatformDescriptor, SdkStatus> getSdkStatus,
        IEnumerable<string> pluginSearchPaths)
    {
        var payload = new
        {
            platforms = descriptors.Select(descriptor =>
            {
                var plugin = descriptor.PluginId == null
                    ? null
                    : PlatformRegistry.Plugins.FirstOrDefault(p => p.Manifest.Id == descriptor.PluginId);
                var sdk = getSdkStatus(descriptor);
                return new
                {
                    name = descriptor.Platform.Name,
                    displayName = descriptor.GetDisplayName(),
                    source = descriptor.PluginId == null ? "built-in" : "plugin",
                    pluginId = descriptor.PluginId,
                    pluginVersion = plugin?.Manifest.Version,
                    defaultArchitecture = descriptor.DefaultArchitecture.ToString(),
                    architectures = descriptor.SupportedArchitectures.Select(architecture => architecture.ToString()),
                    groups = descriptor.Groups,
                    isHost = descriptor.Platform == PlatformFactory.GetHostPlatform(),
                    sdk = new { status = sdk.Status, version = sdk.Version, installPath = sdk.InstallPath, message = sdk.Message }
                };
            }),
            pluginSearchPaths = pluginSearchPaths.Select(path => new { path, exists = Directory.Exists(path) })
        };

        writer.WriteLine(JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static Command CreateInstallCommand()
    {
        var sourceArgument = new Argument<string>("source", "Plugin folder or .zip containing plasmabuild-platform.json");
        var projectOption = new Option<bool>(
            "--project",
            "Install into the current project's .plasmabuild/platforms folder instead of the user folder");
        var forceOption = new Option<bool>("--force", "Replace an installed plugin with the same id");

        var command = new Command("install", "Install a platform plugin")
        {
            sourceArgument,
            projectOption,
            forceOption
        };

        command.SetHandler((string source, bool project, bool force) =>
        {
            Environment.ExitCode = Install(source, project, force);
        }, sourceArgument, projectOption, forceOption);
        return command;
    }

    private static int Install(string source, bool project, bool force)
    {
        var sourcePath = Path.GetFullPath(source);
        string? extractedDirectory = null;

        try
        {
            string pluginDirectory;
            if (File.Exists(sourcePath) && string.Equals(Path.GetExtension(sourcePath), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                extractedDirectory = Path.Combine(Path.GetTempPath(), "PlasmaBuild", "PluginInstall", Guid.NewGuid().ToString("N"));
                ZipFile.ExtractToDirectory(sourcePath, extractedDirectory);
                pluginDirectory = FindPluginRoot(extractedDirectory) ?? extractedDirectory;
            }
            else if (Directory.Exists(sourcePath))
            {
                pluginDirectory = sourcePath;
            }
            else
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] '{source.EscapeMarkup()}' is not a plugin folder or .zip file.");
                return 1;
            }

            var manifestPath = Path.Combine(pluginDirectory, PlatformPluginManifest.FileName);
            if (!File.Exists(manifestPath))
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] No {PlatformPluginManifest.FileName} found in '{source.EscapeMarkup()}'.");
                return 1;
            }

            var manifest = PlatformPluginManifest.Load(manifestPath);
            if (!PlatformPluginApi.IsCompatible(manifest.ApiVersion))
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] Plugin '{manifest.Id.EscapeMarkup()}' targets plugin API {manifest.PluginApiVersion.EscapeMarkup()}, " +
                    $"but this PlasmaBuild provides {PlatformPluginApi.Version.ToString(2)}.");
                return 1;
            }

            var root = project
                ? Path.Combine(Environment.CurrentDirectory, ".plasmabuild", "platforms")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".plasmabuild", "platforms");
            var destination = Path.Combine(root, manifest.Id);

            if (Directory.Exists(destination))
            {
                if (!force)
                {
                    AnsiConsole.MarkupLine(
                        $"[red]Error:[/] Plugin '{manifest.Id.EscapeMarkup()}' is already installed at '{destination.EscapeMarkup()}'. Use --force to replace it.");
                    return 1;
                }

                Directory.Delete(destination, recursive: true);
            }

            CopyDirectory(pluginDirectory, destination);
            AnsiConsole.MarkupLine(
                $"[green]Installed[/] {manifest.Id.EscapeMarkup()} {manifest.Version.EscapeMarkup()} " +
                $"({string.Join(", ", manifest.Platforms).EscapeMarkup()}) to {destination.EscapeMarkup()}");
            return 0;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {exception.Message.EscapeMarkup()}");
            return 1;
        }
        finally
        {
            if (extractedDirectory != null && Directory.Exists(extractedDirectory))
            {
                Directory.Delete(extractedDirectory, recursive: true);
            }
        }
    }

    private static string DescribeSdk(PlatformDescriptor descriptor)
    {
        var status = GetSdkStatus(descriptor);
        return status.Status switch
        {
            "none" => "[dim]no SDK[/]",
            "found" => $"[green]{status.Version!.EscapeMarkup()}[/] [dim]{status.InstallPath!.EscapeMarkup()}[/]",
            "error" => $"[red]error:[/] {status.Message!.EscapeMarkup()}",
            "notFound" => "[red]not found[/]",
            _ => "[dim]unavailable on this host[/]"
        };
    }

    private static SdkStatus GetSdkStatus(PlatformDescriptor descriptor)
    {
        var sdks = PlatformFactory.AllSDKs.Where(sdk => sdk.Platform == descriptor.Platform).ToList();
        if (sdks.Count == 0)
        {
            return new SdkStatus("none");
        }

        foreach (var sdk in sdks.Where(sdk => sdk.IsAvailable))
        {
            try
            {
                var info = sdk.Detect();
                if (info != null)
                {
                    return new SdkStatus("found", info.Version, info.InstallPath);
                }
            }
            catch (Exception exception)
            {
                return new SdkStatus("error", Message: exception.Message);
            }
        }

        return new SdkStatus(sdks.Any(sdk => sdk.IsAvailable) ? "notFound" : "unavailable");
    }

    private static string? FindPluginRoot(string directory)
    {
        return Directory.EnumerateFiles(directory, PlatformPluginManifest.FileName, SearchOption.AllDirectories)
            .Select(Path.GetDirectoryName)
            .OrderBy(path => path!.Length)
            .FirstOrDefault();
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}
