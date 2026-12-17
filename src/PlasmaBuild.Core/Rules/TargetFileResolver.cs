// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Resolves .target.cs files from a name or path.
/// </summary>
public static class TargetFileResolver
{
    /// <summary>
    /// Finds a target file by explicit path, target name, or first match in the search directory.
    /// </summary>
    public static string? ResolveTargetFile(string? target, string? searchDirectory = null)
    {
        var searchDir = searchDirectory ?? Environment.CurrentDirectory;

        if (!string.IsNullOrEmpty(target))
        {
            if (File.Exists(target))
                return Path.GetFullPath(target);

            var withExt = target.EndsWith(".target.cs", StringComparison.OrdinalIgnoreCase)
                ? target
                : $"{target}.target.cs";
            var found = RuleFileSearch.GetFiles(searchDir, withExt).FirstOrDefault();
            if (found != null)
                return found;

            var targetClassSuffix = "Target";
            if (!withExt.EndsWith($"{targetClassSuffix}.target.cs", StringComparison.OrdinalIgnoreCase))
            {
                var withTargetSuffix = target.EndsWith(targetClassSuffix, StringComparison.OrdinalIgnoreCase)
                    ? $"{target}.target.cs"
                    : $"{target}{targetClassSuffix}.target.cs";
                found = RuleFileSearch.GetFiles(searchDir, withTargetSuffix).FirstOrDefault();
                if (found != null)
                    return found;
            }

            return null;
        }

        return RuleFileSearch.GetFiles(searchDir, "*.target.cs").FirstOrDefault();
    }

    /// <summary>
    /// Selects a target rule instance matching the resolved target file or name.
    /// </summary>
    public static TargetRules? SelectTarget(
        IReadOnlyList<TargetRules> targets,
        string? targetName,
        string? targetFilePath)
    {
        if (targets.Count == 0)
            return null;

        if (!string.IsNullOrEmpty(targetName))
        {
            var byName = targets.FirstOrDefault(t =>
                t.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
                $"{t.Name}Target".Equals(targetName, StringComparison.OrdinalIgnoreCase) ||
                t.GetType().Name.Equals($"{targetName}Target", StringComparison.OrdinalIgnoreCase) ||
                t.GetType().Name.Equals(targetName, StringComparison.OrdinalIgnoreCase));

            if (byName != null)
                return byName;

            if (!string.IsNullOrEmpty(targetFilePath))
            {
                var fileName = GetTargetFileBaseName(targetFilePath);
                var byFile = targets.FirstOrDefault(t =>
                    t.GetType().Name.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                    t.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                    $"{t.Name}Target".Equals(fileName, StringComparison.OrdinalIgnoreCase));

                if (byFile != null)
                    return byFile;
            }

            return null;
        }

        if (!string.IsNullOrEmpty(targetFilePath))
        {
            var fileName = GetTargetFileBaseName(targetFilePath);
            var byFile = targets.FirstOrDefault(t =>
                t.GetType().Name.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                t.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                $"{t.Name}Target".Equals(fileName, StringComparison.OrdinalIgnoreCase));

            if (byFile != null)
                return byFile;
        }

        return targets.First();
    }

    private static string GetTargetFileBaseName(string targetFilePath)
    {
        var fileName = Path.GetFileName(targetFilePath);
        if (fileName.EndsWith(".target.cs", StringComparison.OrdinalIgnoreCase))
            return fileName[..^".target.cs".Length];

        return Path.GetFileNameWithoutExtension(fileName);
    }
}
