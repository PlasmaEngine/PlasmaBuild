// Example Game Workspace for Plasma Build System
// Demonstrates an editor target with a visible runtime child player target.

using PlasmaBuild.Core.Rules;
using PlasmaBuild.Core.Configuration;

public class ExampleGameWorkspace : WorkspaceRules
{
    public ExampleGameWorkspace(BuildContext context) : base(context)
    {
        // The workspace only names the editor. ExampleGamePlayer is added to the
        // generated workspace through ExampleGameEditorTarget.RuntimeTargets.
        TargetNames.Add("ExampleGameEditorTarget");
    }
}
