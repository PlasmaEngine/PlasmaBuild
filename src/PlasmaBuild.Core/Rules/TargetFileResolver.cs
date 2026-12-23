// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Resolves .target.cs files from a name or path.
/// </summary>
public static class TargetFileResolver
{
    /// <summary>
    /// Finds a target's rule file by explicit path, file name, or the name of a target class declared in any rule
    /// file. Without a target, returns the first target file in the search directory.
    /// </summary>
    /// <returns>The rule file, or null when an explicit target does not exist or there are no target files.</returns>
    public static string? ResolveTargetFile(string? target, string? searchDirectory = null)
    {
        var searchDir = searchDirectory ?? Environment.CurrentDirectory;

        if (!string.IsNullOrEmpty(target))
        {
            if (File.Exists(target))
                return Path.GetFullPath(target);

            // The file search treats these as wildcards, which would select an arbitrary target.
            if (target.Contains('*') || target.Contains('?'))
                return null;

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

            return FindDeclaringFile(target, searchDir);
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

    /// <summary>
    /// Finds the rule file that declares a target class, for targets that share a file or whose file has another name.
    /// Reads the syntax only, so an unknown target is reported before any rule is compiled or output is cleaned.
    /// </summary>
    private static string? FindDeclaringFile(string target, string searchDirectory)
    {
        var ruleFiles = RuleFileSearch.FindRuleFiles(searchDirectory);
        var classes = ruleFiles.TargetFiles
            .Concat(ruleFiles.AllFiles.Except(ruleFiles.TargetFiles))
            .Where(file => PlatformFolders.IsRuleFileAvailable(Path.GetRelativePath(searchDirectory, file)))
            .SelectMany(file => CSharpSyntaxTree
                .ParseText(File.ReadAllText(file), CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp12))
                .GetCompilationUnitRoot()
                .DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Select(declaration => (File: file, Declaration: declaration)))
            .ToList();
        var baseNames = classes
            .Where(item => item.Declaration.BaseList != null)
            .GroupBy(item => item.Declaration.Identifier.Text)
            .ToDictionary(group => group.Key, group => GetSimpleName(group.First().Declaration.BaseList!.Types[0].Type));

        return classes.FirstOrDefault(item =>
            MatchesTargetName(item.Declaration.Identifier.Text, target) &&
            !item.Declaration.Modifiers.Any(SyntaxKind.AbstractKeyword) &&
            IsTargetClass(item.Declaration.Identifier.Text)).File;

        bool IsTargetClass(string className)
        {
            var visited = new HashSet<string>();
            var current = className;
            while (visited.Add(current) && baseNames.TryGetValue(current, out var baseName))
            {
                if (baseName == nameof(TargetRules))
                    return true;

                current = baseName;
            }

            return false;
        }
    }

    private static string GetSimpleName(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text,
        SimpleNameSyntax simple => simple.Identifier.Text,
        _ => type.ToString()
    };

    /// <summary>
    /// The names <see cref="SelectTarget"/> accepts for a target class; <see cref="TargetRules.Name"/> is the class
    /// name without "Target".
    /// </summary>
    private static bool MatchesTargetName(string className, string target)
    {
        var name = className.Replace("Target", "");
        return new[] { className, name, $"{name}Target" }.Contains(target, StringComparer.OrdinalIgnoreCase) ||
            className.Equals($"{target}Target", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetTargetFileBaseName(string targetFilePath)
    {
        var fileName = Path.GetFileName(targetFilePath);
        if (fileName.EndsWith(".target.cs", StringComparison.OrdinalIgnoreCase))
            return fileName[..^".target.cs".Length];

        return Path.GetFileNameWithoutExtension(fileName);
    }
}
