// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Resolves .workspace.cs files from a name or path.
/// </summary>
public static class WorkspaceFileResolver
{
    /// <summary>
    /// Finds a workspace file by explicit path, workspace name, or first match in the search directory.
    /// </summary>
    public static string? ResolveWorkspaceFile(string? workspace, string? searchDirectory = null)
    {
        var searchDir = searchDirectory ?? Environment.CurrentDirectory;

        if (!string.IsNullOrEmpty(workspace))
        {
            if (File.Exists(workspace))
                return Path.GetFullPath(workspace);

            var withExt = workspace.EndsWith(".workspace.cs", StringComparison.OrdinalIgnoreCase)
                ? workspace
                : $"{workspace}.workspace.cs";
            var found = RuleFileSearch.GetFiles(searchDir, withExt).FirstOrDefault();
            if (found != null)
                return found;

            const string workspaceClassSuffix = "Workspace";
            if (!withExt.EndsWith($"{workspaceClassSuffix}.workspace.cs", StringComparison.OrdinalIgnoreCase))
            {
                var withWorkspaceSuffix = workspace.EndsWith(workspaceClassSuffix, StringComparison.OrdinalIgnoreCase)
                    ? $"{workspace}.workspace.cs"
                    : $"{workspace}{workspaceClassSuffix}.workspace.cs";
                found = RuleFileSearch.GetFiles(searchDir, withWorkspaceSuffix).FirstOrDefault();
                if (found != null)
                    return found;
            }
        }

        return RuleFileSearch.GetFiles(searchDir, "*.workspace.cs").FirstOrDefault();
    }

    /// <summary>
    /// Selects a workspace rule instance matching the resolved workspace file or name.
    /// </summary>
    public static WorkspaceRules? SelectWorkspace(
        IReadOnlyList<WorkspaceRules> workspaces,
        string? workspaceName,
        string? workspaceFilePath)
    {
        if (workspaces.Count == 0)
            return null;

        if (!string.IsNullOrEmpty(workspaceName))
        {
            var byName = workspaces.FirstOrDefault(w =>
                w.Name.Equals(workspaceName, StringComparison.OrdinalIgnoreCase) ||
                $"{w.Name}Workspace".Equals(workspaceName, StringComparison.OrdinalIgnoreCase) ||
                w.GetType().Name.Equals($"{workspaceName}Workspace", StringComparison.OrdinalIgnoreCase) ||
                w.GetType().Name.Equals(workspaceName, StringComparison.OrdinalIgnoreCase));

            if (byName != null)
                return byName;
        }

        if (!string.IsNullOrEmpty(workspaceFilePath))
        {
            var fileName = GetWorkspaceFileBaseName(workspaceFilePath);
            var byFile = workspaces.FirstOrDefault(w =>
                w.GetType().Name.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                w.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                $"{w.Name}Workspace".Equals(fileName, StringComparison.OrdinalIgnoreCase));

            if (byFile != null)
                return byFile;
        }

        return workspaces.First();
    }

    private static string GetWorkspaceFileBaseName(string workspaceFilePath)
    {
        var fileName = Path.GetFileName(workspaceFilePath);
        if (fileName.EndsWith(".workspace.cs", StringComparison.OrdinalIgnoreCase))
            return fileName[..^".workspace.cs".Length];

        return Path.GetFileNameWithoutExtension(fileName);
    }
}