// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// The translation units a module compiles for a target, as the action graph sees them.
/// </summary>
public static class ModuleSourceFiles
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// Lists the module's C, C++ and (on Apple platforms) Objective-C sources, plus sources the target's pre-build
    /// steps declare inside the module, sorted. Files in <c>Platforms/&lt;Name&gt;/</c> folders are only listed for
    /// that platform or group.
    /// </summary>
    /// <param name="module">The module.</param>
    /// <param name="target">The target that compiles the module.</param>
    /// <param name="context">The build context (project root and platform).</param>
    /// <param name="enumerateFiles">Lists every file below a directory; defaults to the file system.</param>
    public static IReadOnlyList<string> Collect(
        ModuleRules module,
        TargetRules target,
        BuildContext context,
        Func<string, IReadOnlyList<string>>? enumerateFiles = null)
    {
        enumerateFiles ??= EnumerateFiles;
        var sourceDirectory = Path.Combine(context.ProjectRoot, module.SourceDirectory ?? $"Source/{module.Name}");

        // Objective-C (.m) and Objective-C++ (.mm) sources build only for Apple platforms; other toolchains cannot compile them.
        var compilesObjectiveC = PlatformRegistry.IsInGroup(context.Platform, "Apple");

        return enumerateFiles(sourceDirectory)
            .Concat(target.PreBuildSteps.SelectMany(step => step.Outputs)
                .Select(path => Path.GetFullPath(path, context.ProjectRoot))
                .Where(path => IsWithinDirectory(sourceDirectory, path)))
            .Where(path => IsCompiledSourceFile(path, compilesObjectiveC))
            .Where(path => PlatformFolders.IsIncludedForPlatform(Path.GetRelativePath(sourceDirectory, path), context.Platform))
            .Concat(CollectAdditionalSources(module, context, enumerateFiles, compilesObjectiveC))
            .Distinct(PathComparer)
            .OrderBy(path => path, PathComparer)
            .ToList();
    }

    /// <summary>
    /// Whether the target's rules ask for the module to be compiled in unity batches. Vendor code often relies on
    /// file-local names and macros, so third-party modules need an explicit opt-in. The build's global switch
    /// (<see cref="BuildContext.UseUnityBuild"/>) is checked separately.
    /// </summary>
    public static bool UsesUnityBuild(ModuleRules module, TargetRules target) =>
        module.UseUnityBuild ?? (target.UseUnityBuild && module.Type != ModuleType.ThirdParty);

    /// <summary>
    /// Sources from <see cref="ModuleRules.AdditionalSourceDirectories"/> that build for the context's platform. A root
    /// inside the project is filtered by its project-relative path, so a root inside a <c>Platforms/&lt;Name&gt;/</c>
    /// folder builds only for that platform; roots outside the project are filtered by the path below the root.
    /// </summary>
    private static IEnumerable<string> CollectAdditionalSources(
        ModuleRules module,
        BuildContext context,
        Func<string, IReadOnlyList<string>> enumerateFiles,
        bool compilesObjectiveC)
    {
        foreach (var directory in module.AdditionalSourceDirectories.Distinct(PathComparer))
        {
            var root = Path.GetFullPath(directory, context.ProjectRoot);
            var filterBase = IsWithinDirectory(context.ProjectRoot, root) ? context.ProjectRoot : root;

            foreach (var path in enumerateFiles(root))
            {
                if (IsCompiledSourceFile(path, compilesObjectiveC) &&
                    PlatformFolders.IsIncludedForPlatform(Path.GetRelativePath(filterBase, path), context.Platform))
                {
                    yield return path;
                }
            }
        }
    }

    private static bool IsCompiledSourceFile(string path, bool compilesObjectiveC) =>
        Path.GetExtension(path) is ".cpp" or ".cc" or ".cxx" or ".c" ||
        (compilesObjectiveC && Path.GetExtension(path) is ".m" or ".mm");

    private static IReadOnlyList<string> EnumerateFiles(string directory) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Select(Path.GetFullPath).ToList()
            : [];

    internal static bool IsWithinDirectory(string directory, string path)
    {
        var relative = Path.GetRelativePath(directory, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
