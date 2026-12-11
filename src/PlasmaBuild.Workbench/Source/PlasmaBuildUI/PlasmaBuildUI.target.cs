using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

/// <summary>
/// PlasmaBuildUI.exe, the Workbench. It links PlasmaUI's static libraries (plUiBase, plUiCore, plUiWidgets, plUiApp
/// and the DX12, Win32 and FreeType modules); only FreeType's DLL is staged next to it.
/// </summary>
public class PlasmaBuildUITarget : TargetRules
{
    public PlasmaBuildUITarget(BuildContext context) : base(context)
    {
        Type = TargetType.Executable;
        OutputName = "PlasmaBuildUI";

        SupportedPlatforms.Clear();
        SupportedPlatforms.Add(TargetPlatform.Windows);

        UsePCHFiles = false;
        UseUnityBuild = false;
        UseAdaptiveUnityBuild = false;
        GenerateDebugInfo = true;
        UseIncrementalLinking = Context.Configuration is BuildConfiguration.Debug or BuildConfiguration.Development;

        TargetDependencies.Add("UiBase");
        TargetDependencies.Add("UiCore");
        TargetDependencies.Add("UiWidgets");
        TargetDependencies.Add("UiBackendDX12");
        TargetDependencies.Add("UiPlatformWin32");
        TargetDependencies.Add("UiFontFreeType");
        TargetDependencies.Add("UiApp");

        // A window without a console. The entry point stays main (see PlasmaBuildUIModule).
        WindowsSettings.Subsystem = WindowsSubsystem.Windows;

        ExtraModules.Add("PlasmaBuildUIModule");
    }
}
