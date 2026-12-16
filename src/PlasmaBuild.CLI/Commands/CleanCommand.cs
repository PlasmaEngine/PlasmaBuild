// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using Spectre.Console;

namespace PlasmaBuild.CLI.Commands;

public static class CleanCommand
{
    private const string MonolithicSuffix = "_Monolithic";

    /// <summary>
    /// Extensions of the files a target's link step writes next to its output name.
    /// </summary>
    private static readonly string[] TargetOutputExtensions =
        [".exe", ".dll", ".lib", ".so", ".a", ".dylib", ".pdb", ".exp", ".ilk", ".map", ".link.rsp", ".archive.rsp", ""];

    public static Command Create()
    {
        var command = new Command("clean", "Clean build outputs");

        var targetArgument = new Argument<string?>(
            "target",
            () => null,
            "The target to clean (default: all build outputs)");

        var platformOption = new Option<string?>(
            ["--platform", "-p"],
            "Target platform (or all if not specified)");

        var configOption = new Option<string?>(
            ["--configuration", "-c"],
            "Build configuration (or all if not specified)");

        var allOption = new Option<bool>(
            "--all",
            "Clean all platforms and configurations");

        command.AddArgument(targetArgument);
        command.AddOption(platformOption);
        command.AddOption(configOption);
        command.AddOption(allOption);

        command.SetHandler(async (context) =>
        {
            var target = context.ParseResult.GetValueForArgument(targetArgument);
            var platform = context.ParseResult.GetValueForOption(platformOption);
            var config = context.ParseResult.GetValueForOption(configOption);
            var all = context.ParseResult.GetValueForOption(allOption);

            context.ExitCode = target != null && !all
                ? await ExecuteTargetCleanAsync(Environment.CurrentDirectory, target, platform, config, context.GetCancellationToken())
                : await ExecuteCleanAsync(target, platform, config, all);
        });

        return command;
    }

    /// <summary>
    /// Cleans whole <c>&lt;Platform&gt;[_&lt;Architecture&gt;]_&lt;Configuration&gt;</c> output folders (every
    /// architecture, modular and monolithic), which a target shares with its dependencies; <paramref name="target"/> does not narrow it. Without a platform and
    /// configuration, or with <paramref name="all"/>, cleans all build outputs. Returns 1 when an option is invalid
    /// or a folder could not be deleted.
    /// </summary>
    public static Task<int> ExecuteCleanAsync(
        string? target,
        string? platform,
        string? configuration,
        bool all = false)
    {
        return Task.FromResult(CleanFolders(Environment.CurrentDirectory, platform, configuration, all, monolithic: null));
    }

    /// <summary>
    /// Cleans output folders under <paramref name="projectRoot"/>.
    /// </summary>
    /// <param name="projectRoot">Folder that holds <c>Intermediate</c> and <c>Binaries</c>.</param>
    /// <param name="platform">Platform to clean, or null for all.</param>
    /// <param name="configuration">Configuration to clean, or null for all.</param>
    /// <param name="all">Clean all build outputs, ignoring the filters.</param>
    /// <param name="monolithic">Only monolithic folders (true), only modular folders (false), or both (null).</param>
    /// <param name="architecture">Architecture to clean, or null for all.</param>
    internal static int CleanFolders(
        string projectRoot, string? platform, string? configuration, bool all, bool? monolithic, TargetArchitecture? architecture = null)
    {
        var intermediateDir = Path.Combine(projectRoot, "Intermediate");
        var binariesDir = Path.Combine(projectRoot, "Binaries");
        var directories = new List<string>();

        if (all || (string.IsNullOrEmpty(platform) && string.IsNullOrEmpty(configuration)))
        {
            directories.AddRange(new[] { intermediateDir, binariesDir }.Where(Directory.Exists));
        }
        else
        {
            if (!TryResolveFilters(projectRoot, platform, configuration, out var platformName, out var configurationName, out var error))
            {
                WriteError(error);
                return 1;
            }

            directories.AddRange(new[] { intermediateDir, binariesDir }
                .SelectMany(root => FindOutputFolders(root, platformName, configurationName, monolithic, architecture)));
        }

        return DeleteAll(projectRoot, directories, []);
    }

    /// <summary>
    /// Cleans one target: its intermediate folder and the files its link step writes, in every matching
    /// platform and configuration folder. Other targets' outputs are kept.
    /// </summary>
    internal static async Task<int> ExecuteTargetCleanAsync(string projectRoot, string target, string? platform, string? configuration, CancellationToken ct)
    {
        if (!TryResolveFilters(projectRoot, platform, configuration, out var platformName, out var configurationName, out var error))
        {
            WriteError(error);
            return 1;
        }

        var folders = new[] { "Intermediate", "Binaries" }
            .SelectMany(root => FindOutputFolders(Path.Combine(projectRoot, root), platformName, configurationName, monolithic: null))
            .Select(Path.GetFileName)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (folders.Count == 0)
        {
            WriteInfo("[yellow]Nothing to clean.[/]");
            return 0;
        }

        var targetFile = TargetFileResolver.ResolveTargetFile(target, projectRoot);
        CompiledRules compiledRules;
        try
        {
            compiledRules = await new RuleCompiler(Path.Combine(projectRoot, "Intermediate", "RuleCache"))
                .CompileRulesAsync(projectRoot, ct);
        }
        catch (Exception exception) when (exception is RuleCompilationException or InvalidOperationException)
        {
            WriteError($"Error compiling rules: {exception.Message}");
            return 1;
        }

        var directories = new List<string>();
        var files = new List<string>();
        var found = false;
        foreach (var folder in folders)
        {
            if (!TryParseOutputFolder(folder, out var folderPlatform, out var folderArchitecture, out var folderConfiguration, out var folderMonolithic))
            {
                continue;
            }

            var context = new BuildContext
            {
                Platform = folderPlatform,
                Architecture = folderArchitecture,
                Configuration = folderConfiguration,
                ProjectRoot = projectRoot,
                IntermediateDirectory = Path.Combine(projectRoot, "Intermediate", folder),
                OutputDirectory = Path.Combine(projectRoot, "Binaries", folder),
                LinkType = folderMonolithic ? LinkType.Monolithic : PlatformRegistry.Get(folderPlatform)?.DefaultLinkType ?? LinkType.Default
            };

            TargetRules? rules;
            try
            {
                rules = TargetFileResolver.SelectTarget(compiledRules.CreateTargetRules(context), target, targetFile);
            }
            catch (Exception exception) when (exception is RuleInstantiationException or InvalidOperationException)
            {
                WriteError($"Error creating targets for {folder}: {exception.Message}");
                return 1;
            }

            // SelectTarget falls back to the first target when the name matches none; only clean a real match.
            var isRuleFile = target.EndsWith(".target.cs", StringComparison.OrdinalIgnoreCase);
            if (rules == null ||
                (!isRuleFile &&
                 !rules.Name.Equals(target, StringComparison.OrdinalIgnoreCase) &&
                 !rules.GetType().Name.Equals(target, StringComparison.OrdinalIgnoreCase) &&
                 !rules.GetType().Name.Equals($"{target}Target", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            found = true;
            var (targetDirectories, targetFiles) = GetTargetOutputs(projectRoot, context, rules);
            directories.AddRange(targetDirectories);
            files.AddRange(targetFiles);
        }

        if (!found)
        {
            WriteError($"Unknown target '{target}'.");
            return 1;
        }

        return DeleteAll(projectRoot, directories.Where(Directory.Exists).ToList(), files.Where(File.Exists).ToList());
    }

    /// <summary>
    /// The intermediate folder and output files of one target in one output folder.
    /// </summary>
    internal static (IReadOnlyList<string> Directories, IReadOnlyList<string> Files) GetTargetOutputs(
        string projectRoot,
        BuildContext context,
        TargetRules target)
    {
        var outputBase = Path.GetFullPath(
            Path.Combine(target.OutputDirectory ?? context.OutputDirectory, target.OutputName ?? target.Name),
            projectRoot);
        var buildRoots = new[] { "Intermediate", "Binaries" }
            .Select(root => Path.GetFullPath(Path.Combine(projectRoot, root)) + Path.DirectorySeparatorChar)
            .ToList();
        var stepOutputs = target.PreBuildSteps.Concat(target.PostBuildSteps)
            .SelectMany(step => step.Outputs)
            .Select(path => Path.GetFullPath(path, projectRoot))
            // Generated files in the source tree are inputs of other builds; only build folders are cleaned.
            .Where(path => buildRoots.Any(root => path.StartsWith(root, StringComparison.OrdinalIgnoreCase)));
        var directories = new List<string> { Path.Combine(context.IntermediateDirectory, "Targets", target.Name) };
        if (context.Platform == TargetPlatform.Mac && buildRoots.Any(root => outputBase.StartsWith(root, StringComparison.Ordinal)))
        {
            if (target.Type == TargetType.Executable)
            {
                directories.Add(outputBase + ".dSYM");
                if (target.MacSettings.AppBundle)
                    directories.Add(outputBase + ".app");
            }
            else if (target.Type == TargetType.SharedLibrary)
            {
                directories.Add(outputBase + ".dylib.dSYM");
            }
        }

        return (
            directories,
            TargetOutputExtensions.Select(extension => outputBase + extension).Concat(stepOutputs).Distinct().ToList());
    }

    /// <summary>
    /// Folders below <paramref name="root"/> named <c>&lt;Platform&gt;[_&lt;Architecture&gt;]_&lt;Configuration&gt;</c>,
    /// optionally ending in <c>_Monolithic</c>; a null filter matches any value, and a platform or configuration
    /// filter matches the folders of every architecture unless <paramref name="architecture"/> is given; a folder
    /// without an architecture is its platform's default architecture.
    /// </summary>
    internal static IReadOnlyList<string> FindOutputFolders(
        string root, string? platform, string? configuration, bool? monolithic, TargetArchitecture? architecture = null)
    {
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Directory.GetDirectories(root)
            .Where(directory =>
                TrySplitOutputFolder(Path.GetFileName(directory), out var folderPlatform, out var folderArchitecture, out var folderConfiguration, out var isMonolithic) &&
                (monolithic == null || monolithic == isMonolithic) &&
                (platform == null || folderPlatform.Equals(platform, StringComparison.OrdinalIgnoreCase)) &&
                (configuration == null || folderConfiguration.ToString().Equals(configuration, StringComparison.OrdinalIgnoreCase)) &&
                (architecture == null || IsArchitecture(folderPlatform, folderArchitecture, architecture.Value)))
            .ToList();
    }

    /// <summary>
    /// Reads a registered platform's output folder name. A folder without an architecture is the platform's default
    /// architecture.
    /// </summary>
    internal static bool TryParseOutputFolder(
        string folder,
        out TargetPlatform platform,
        out TargetArchitecture architecture,
        out BuildConfiguration configuration,
        out bool monolithic)
    {
        platform = TargetPlatform.Unknown;
        architecture = TargetArchitecture.Unknown;
        if (!TrySplitOutputFolder(folder, out var platformName, out var folderArchitecture, out configuration, out monolithic) ||
            !TargetPlatform.TryParse(platformName, out platform) ||
            PlatformRegistry.Get(platform) == null)
        {
            return false;
        }

        // Matches BuildFolders: the folder of the platform's default architecture does not name it.
        architecture = folderArchitecture ?? PlatformRegistry.Get(platform)?.DefaultArchitecture ?? TargetArchitecture.X64;
        return true;
    }

    private static bool TrySplitOutputFolder(
        string folder,
        out string platform,
        out TargetArchitecture? architecture,
        out BuildConfiguration configuration,
        out bool monolithic)
    {
        platform = string.Empty;
        architecture = null;
        configuration = BuildConfiguration.Development;
        monolithic = folder.EndsWith(MonolithicSuffix, StringComparison.OrdinalIgnoreCase);
        var baseName = monolithic ? folder[..^MonolithicSuffix.Length] : folder;
        var separator = baseName.LastIndexOf('_');
        if (separator <= 0 || !IsEnumName(baseName[(separator + 1)..], out configuration))
        {
            return false;
        }

        platform = baseName[..separator];
        var architectureSeparator = platform.LastIndexOf('_');
        if (architectureSeparator > 0 &&
            IsEnumName<TargetArchitecture>(platform[(architectureSeparator + 1)..], out var folderArchitecture) &&
            folderArchitecture != TargetArchitecture.Unknown)
        {
            architecture = folderArchitecture;
            platform = platform[..architectureSeparator];
        }

        return true;
    }

    private static bool IsArchitecture(string platform, TargetArchitecture? folderArchitecture, TargetArchitecture architecture) =>
        folderArchitecture == null
            ? BuildFolders.IsDefaultArchitecture(TargetPlatform.TryParse(platform, out var parsed) ? parsed : TargetPlatform.Unknown, architecture)
            : folderArchitecture == architecture;

    private static bool IsEnumName<TEnum>(string name, out TEnum value) where TEnum : struct, Enum
    {
        value = default;
        return Enum.GetNames<TEnum>().Contains(name, StringComparer.OrdinalIgnoreCase) &&
            Enum.TryParse(name, ignoreCase: true, out value);
    }

    private static bool TryResolveFilters(
        string projectRoot,
        string? platform,
        string? configuration,
        out string? platformName,
        out string? configurationName,
        out string error)
    {
        platformName = null;
        configurationName = null;
        error = string.Empty;
        if (!string.IsNullOrEmpty(configuration))
        {
            if (!PlatformArguments.TryParseConfiguration(configuration, out var parsedConfiguration, out error))
            {
                return false;
            }

            configurationName = parsedConfiguration.ToString();
        }

        if (!string.IsNullOrEmpty(platform))
        {
            if (PlatformArguments.TryParsePlatform(platform, out var parsedPlatform, out var platformError))
            {
                platformName = parsedPlatform.ToString();
            }
            else if (HasOutputFolders(projectRoot, platform, configurationName))
            {
                // Outputs of a platform whose plugin is no longer installed can still be cleaned.
                platformName = platform;
            }
            else
            {
                error = platformError;
                return false;
            }
        }

        return true;
    }

    private static bool HasOutputFolders(string projectRoot, string platform, string? configuration) =>
        new[] { "Intermediate", "Binaries" }.Any(root =>
            FindOutputFolders(Path.Combine(projectRoot, root), platform, configuration, monolithic: null).Count > 0);

    private static int DeleteAll(string projectRoot, IReadOnlyList<string> directories, IReadOnlyList<string> files)
    {
        directories = directories.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        files = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (directories.Count == 0 && files.Count == 0)
        {
            WriteInfo("[yellow]Nothing to clean.[/]");
            return 0;
        }

        WriteInfo($"[blue]Cleaning {directories.Count} director{(directories.Count == 1 ? "y" : "ies")} and {files.Count} file(s)...[/]");
        var failures = 0;
        foreach (var path in directories.Concat(files))
        {
            var relative = Path.GetRelativePath(projectRoot, path).EscapeMarkup();
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
                else
                {
                    File.Delete(path);
                }

                WriteInfo($"  [green]✓[/] {relative}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures++;
                AnsiConsole.MarkupLine($"  [red]✗[/] {relative}: {ex.Message.EscapeMarkup()}");
            }
        }

        if (failures > 0)
        {
            WriteError($"Clean failed: {failures} item(s) could not be deleted.");
            return 1;
        }

        AnsiConsole.MarkupLine("[green]Clean complete.[/]");
        return 0;
    }

    private static void WriteInfo(string markup)
    {
        if (CliOutput.Verbosity != OutputVerbosity.Quiet)
        {
            AnsiConsole.MarkupLine(markup);
        }
    }

    private static void WriteError(string message) => AnsiConsole.MarkupLine($"[red]Error:[/] {message.EscapeMarkup()}");
}
