// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Generators;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms;
using PlasmaBuild.Platforms.Apple;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Collects what the Xcode generator needs by resolving the selected targets for macOS in every configuration.
/// </summary>
internal static class XcodeProjectBuilder
{
    private static readonly HashSet<string> ShownExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".c", ".cc", ".cpp", ".cxx", ".m", ".mm",
        ".h", ".hh", ".hpp", ".hxx", ".inl", ".ipp"
    };

    private static readonly string[] RuleFileSuffixes = [".module.cs", ".target.cs", ".workspace.cs", ".pb.cs"];

    private static readonly HashSet<string> CppExtensions = new(StringComparer.OrdinalIgnoreCase) { ".cpp", ".cc", ".cxx" };
    private static readonly HashSet<string> ObjectiveCppExtensions = new(StringComparer.OrdinalIgnoreCase) { ".mm" };
    private static readonly HashSet<string> CExtensions = new(StringComparer.OrdinalIgnoreCase) { ".c" };
    private static readonly HashSet<string> ObjectiveCExtensions = new(StringComparer.OrdinalIgnoreCase) { ".m" };

    private const char FlagValueSeparator = '\n';

    /// <summary>
    /// Generates the Xcode workspace for a workspace rule or a single target.
    /// </summary>
    /// <param name="projectRoot">Repository root holding the rule files.</param>
    /// <param name="compiledRules">Rules compiled from <paramref name="projectRoot"/>.</param>
    /// <param name="name">Workspace or target name; names the generated workspace and project.</param>
    /// <param name="selectTargets">Picks the requested targets from the rules created for one configuration, most important first.</param>
    /// <returns>The generated workspace path.</returns>
    public static async Task<string> GenerateAsync(
        string projectRoot,
        CompiledRules compiledRules,
        string name,
        Func<BuildContext, IReadOnlyList<TargetRules>, IReadOnlyList<ModuleRules>, IReadOnlyList<TargetRules>> selectTargets)
    {
        var architecture = PlatformFactory.GetHostArchitecture() == TargetArchitecture.X64 ? TargetArchitecture.X64 : TargetArchitecture.ARM64;
        var sdk = PlatformFactory.GetSDK(TargetPlatform.Mac)?.Detect() ?? throw new InvalidOperationException(
            MacSDK.LastError ?? "Xcode projects are generated on macOS with Xcode or the Command Line Tools installed (xcode-select --install).");
        var toolchain = PlatformFactory.CreateToolchain(TargetPlatform.Mac, architecture)
            ?? throw new InvalidOperationException($"Could not create the macOS toolchain for {architecture}.");

        var targetsByName = new Dictionary<string, (TargetRules Rules, Dictionary<BuildConfiguration, string> Outputs)>(StringComparer.OrdinalIgnoreCase);
        var targetOrder = new List<string>();
        var requestedTargets = new List<string>();
        var moduleDirectories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var compiledSources = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var indexSettings = new Dictionary<string, Dictionary<BuildConfiguration, XcodeIndexSettings>>(StringComparer.OrdinalIgnoreCase);

        foreach (var configuration in XcodeGenerator.Configurations)
        {
            // Unity and PCH off: every real source gets its own compile action, and the settings are the plain ones.
            var context = new BuildContext
            {
                Platform = TargetPlatform.Mac,
                Architecture = architecture,
                Configuration = configuration,
                ProjectRoot = projectRoot,
                IntermediateDirectory = Path.Combine(projectRoot, "Intermediate", BuildFolders.GetFolderName(TargetPlatform.Mac, architecture, configuration)),
                OutputDirectory = Path.Combine(projectRoot, "Binaries", BuildFolders.GetFolderName(TargetPlatform.Mac, architecture, configuration)),
                UseUnityBuild = false,
                UsePCH = false
            };

            var targets = compiledRules.CreateTargetRules(context);
            var modules = compiledRules.CreateModuleRules(context);
            var graphBuilder = new ActionGraphBuilder(context, toolchain, new Sha256DigestCalculator()) { GenerationOnly = true };
            var processed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var actions = new List<BuildAction>();

            foreach (var selected in selectTargets(context, targets, modules))
            {
                if (!requestedTargets.Contains(selected.Name, StringComparer.OrdinalIgnoreCase)) requestedTargets.Add(selected.Name);
                foreach (var target in TargetDependencyResolver.ResolveBuildOrder(selected, targets))
                {
                    if (!processed.Add(target.Name) || !target.Enabled ||
                        (target.SupportedPlatforms.Count > 0 && !target.SupportedPlatforms.Contains(TargetPlatform.Mac)))
                    {
                        continue;
                    }

                    if (!targetsByName.TryGetValue(target.Name, out var entry))
                    {
                        entry = (target, new Dictionary<BuildConfiguration, string>());
                        targetsByName[target.Name] = entry;
                        targetOrder.Add(target.Name);
                    }

                    entry.Outputs[configuration] = GetOutputPath(target, context, toolchain);

                    var plan = ModuleOwnershipResolver.Resolve(target, targets, modules);
                    foreach (var module in plan.CompileModules)
                    {
                        moduleDirectories.TryAdd(module.Name,
                            Path.GetFullPath(Path.Combine(projectRoot, module.SourceDirectory ?? $"Source/{module.Name}")));
                    }

                    var importLibraries = plan.ImportTargets.Select(import => Path.Combine(
                        import.OutputDirectory ?? context.OutputDirectory,
                        toolchain.GetImportLibraryFileName(import.OutputName ?? import.Name, import.Type))).ToList();
                    actions.AddRange(graphBuilder.Build(target, plan.CompileModules, plan.ReferencedModules, importLibraries).Actions);
                }
            }

            foreach (var group in actions.Where(action => action.ModuleName != null).GroupBy(action => action.ModuleName!, StringComparer.OrdinalIgnoreCase))
            {
                var commands = group.Select(CompileCommandsGenerator.ReadCompileCommand).Where(command => command != null)
                    .Select(command => command!.Value).ToList();
                if (commands.Count == 0)
                {
                    continue;
                }

                if (!compiledSources.TryGetValue(group.Key, out var sources))
                {
                    compiledSources[group.Key] = sources = new HashSet<string>(StringComparer.Ordinal);
                }

                sources.UnionWith(commands.Select(command => command.SourceFile));

                if (!indexSettings.TryGetValue(group.Key, out var perConfiguration))
                {
                    indexSettings[group.Key] = perConfiguration = [];
                }

                perConfiguration[configuration] = CreateIndexSettings(commands);
            }
        }

        var xcodeModules = AssignFiles(moduleDirectories)
            .Where(entry => compiledSources.ContainsKey(entry.Key) || entry.Value.Count > 0)
            .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => new XcodeModule
            {
                Name = entry.Key,
                Files = entry.Value.Concat(compiledSources.GetValueOrDefault(entry.Key) ?? []).Distinct(StringComparer.Ordinal).ToList(),
                CompiledSources = compiledSources.TryGetValue(entry.Key, out var sources) ? sources.ToList() : [],
                IndexSettings = indexSettings.TryGetValue(entry.Key, out var settings) ? settings : []
            })
            .ToList();

        // Requested targets come first in the order given (Xcode selects the first scheme), then dependencies by name.
        var orderedTargets = requestedTargets.Where(targetsByName.ContainsKey)
            .Concat(targetOrder.Where(name => !requestedTargets.Contains(name, StringComparer.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase));
        var xcodeTargets = orderedTargets.Select(targetName => new XcodeTarget
        {
            Name = targetsByName[targetName].Rules.Name,
            Type = targetsByName[targetName].Rules.Type,
            OutputPaths = targetsByName[targetName].Outputs
        }).ToList();

        var generator = new XcodeGenerator(
            projectRoot,
            Environment.ProcessPath ?? "plasmabuild",
            architecture,
            sdk.AdditionalPaths.GetValueOrDefault("DeploymentTarget", MacSDK.DefaultDeploymentTarget));
        return await generator.GenerateAsync(name, xcodeTargets, xcodeModules);
    }

    private static string GetOutputPath(TargetRules target, BuildContext context, Core.Interfaces.IToolchain toolchain)
    {
        var extension = target.Type switch
        {
            TargetType.Executable => toolchain.ExecutableExtension,
            TargetType.SharedLibrary => toolchain.SharedLibraryExtension,
            TargetType.StaticLibrary => toolchain.StaticLibraryExtension,
            _ => string.Empty
        };

        var directory = target.OutputDirectory ?? context.OutputDirectory;
        return Path.GetFullPath(Path.Combine(
            Path.IsPathRooted(directory) ? directory : Path.Combine(context.ProjectRoot, directory),
            (target.OutputName ?? target.Name) + extension));
    }

    /// <summary>
    /// Lists the browsable files of each module. A file belongs to the module with the deepest source directory
    /// containing it, so nested modules (vendored dependencies inside a library) do not list each other's files.
    /// </summary>
    private static Dictionary<string, List<string>> AssignFiles(Dictionary<string, string> moduleDirectories)
    {
        var result = moduleDirectories.Keys.ToDictionary(name => name, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        var owners = moduleDirectories
            .GroupBy(entry => entry.Value, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.Key).Order(StringComparer.OrdinalIgnoreCase).First(), StringComparer.Ordinal);

        foreach (var directory in owners.Keys.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                var fileName = Path.GetFileName(file);
                if (!ShownExtensions.Contains(Path.GetExtension(file)) &&
                    !RuleFileSuffixes.Any(suffix => fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                // The deepest module directory that contains the file owns it.
                var owner = owners
                    .Where(entry => file.StartsWith(entry.Key + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    .MaxBy(entry => entry.Key.Length);
                if (owner.Key == directory)
                {
                    result[owner.Value].Add(file);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Splits a module's compiler arguments into the settings Xcode's indexer understands. Xcode has one set of
    /// settings per index target, so every compiled source of the module contributes: the include paths and
    /// definitions are those of all its sources, and the other flags those every source is compiled with, so a flag
    /// of one kind of file (Objective-C, C) does not reach the others.
    /// </summary>
    internal static XcodeIndexSettings CreateIndexSettings(IReadOnlyList<(string SourceFile, IReadOnlyList<string> Arguments)> commands)
    {
        var settings = new XcodeIndexSettings();
        if (commands.Count == 0)
        {
            return settings;
        }

        var parsed = commands.Select(command => ParseArguments(command.SourceFile, command.Arguments)).ToList();
        foreach (var arguments in parsed)
        {
            settings.IncludePaths.AddRange(arguments.IncludePaths.Where(path => !settings.IncludePaths.Contains(path, StringComparer.Ordinal)));
            settings.Definitions.AddRange(arguments.Definitions.Where(definition => !settings.Definitions.Contains(definition, StringComparer.Ordinal)));
        }

        foreach (var flag in parsed[0].OtherFlags.Where(flag => parsed.All(arguments => arguments.OtherFlags.Contains(flag))))
        {
            settings.OtherFlags.AddRange(flag.Split(FlagValueSeparator));
        }

        settings.CppStandard = FindStandard(commands, CppExtensions) ?? FindStandard(commands, ObjectiveCppExtensions);
        settings.CStandard = FindStandard(commands, CExtensions) ?? FindStandard(commands, ObjectiveCExtensions);
        return settings;
    }

    private static ParsedArguments ParseArguments(string source, IReadOnlyList<string> arguments)
    {
        // Arguments that take a value in the next argument, and those Xcode supplies or that do not affect parsing.
        string[] withValue = ["-o", "-MF", "-MT", "-MQ", "-isysroot", "-x", "-include-pch", "-arch", "-target"];
        string[] ignored = ["-c", "-MMD", "-MD", "-fPIC", "-g", "-Werror", "-fobjc-arc"];
        var parsed = new ParsedArguments();

        for (var i = 1; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (withValue.Contains(argument)) { i++; continue; }
            if (ignored.Contains(argument) || argument == source || argument.StartsWith("--target=", StringComparison.Ordinal) ||
                argument.StartsWith("-O", StringComparison.Ordinal) || argument.StartsWith("-std=", StringComparison.Ordinal))
            {
                continue;
            }

            if (argument is "-I" or "-isystem" or "-iquote" && i + 1 < arguments.Count) { parsed.IncludePaths.Add(arguments[++i]); continue; }
            if (argument.StartsWith("-I", StringComparison.Ordinal)) { parsed.IncludePaths.Add(argument[2..]); continue; }
            if (argument == "-D" && i + 1 < arguments.Count) { parsed.Definitions.Add(arguments[++i]); continue; }
            if (argument.StartsWith("-D", StringComparison.Ordinal)) { parsed.Definitions.Add(argument[2..]); continue; }
            if (argument is "-include" && i + 1 < arguments.Count) { parsed.OtherFlags.Add(argument + FlagValueSeparator + arguments[++i]); continue; }

            parsed.OtherFlags.Add(argument);
        }

        return parsed;
    }

    private static string? FindStandard(IReadOnlyList<(string SourceFile, IReadOnlyList<string> Arguments)> commands, HashSet<string> extensions) =>
        commands.Where(command => extensions.Contains(Path.GetExtension(command.SourceFile)))
            .Select(command => FindStandard(command.Arguments))
            .FirstOrDefault(standard => standard != null);

    /// <summary>
    /// Settings of one compile command. A flag that takes a value is one entry, the two joined by
    /// <see cref="FlagValueSeparator"/>, so they are compared and kept together.
    /// </summary>
    private sealed class ParsedArguments
    {
        public List<string> IncludePaths { get; } = [];
        public List<string> Definitions { get; } = [];
        public List<string> OtherFlags { get; } = [];
    }

    // Xcode's CLANG_CXX_LANGUAGE_STANDARD and GCC_C_LANGUAGE_STANDARD take the -std= value as is.
    private static string? FindStandard(IReadOnlyList<string>? arguments) =>
        arguments?.LastOrDefault(argument => argument.StartsWith("-std=", StringComparison.Ordinal))?["-std=".Length..];
}
