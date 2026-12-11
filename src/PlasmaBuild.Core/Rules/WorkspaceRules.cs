// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Base class for workspace definitions. Inherit from this class in .workspace.cs files.
/// Workspaces group multiple targets for IDE/project generation while builds remain single-target.
/// </summary>
public abstract class WorkspaceRules
{
    /// <summary>
    /// The build context for this workspace.
    /// </summary>
    protected BuildContext Context { get; }

    /// <summary>
    /// Name of the workspace, derived from the class name by convention.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Path to the .workspace.cs rule file that created this workspace.
    /// </summary>
    public string? RuleFilePath { get; internal set; }

    /// <summary>
    /// Explicit target names included in this workspace.
    /// </summary>
    public List<string> TargetNames { get; } = [];

    protected WorkspaceRules(BuildContext context)
    {
        Context = context;
        Name = GetType().Name.EndsWith("Workspace", StringComparison.Ordinal)
            ? GetType().Name[..^"Workspace".Length]
            : GetType().Name;
    }
}
