using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

/// <summary>
/// The PlasmaBuild Workbench: the desktop app and its headless tests. PlasmaUI's own workspace, samples and tests sit
/// in ThirdParty/PlasmaUI and are not part of this workspace.
/// </summary>
public class PlasmaBuildWorkbenchWorkspace : WorkspaceRules
{
    public PlasmaBuildWorkbenchWorkspace(BuildContext context) : base(context)
    {
        TargetNames.Add("PlasmaBuildUI");
        TargetNames.Add("PlasmaBuildUITests");
    }
}
