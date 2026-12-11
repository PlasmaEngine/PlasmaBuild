using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

/// <summary>
/// The Workbench's views: the shell, the Build, Project, Coordinator and Settings screens, and their widgets.
/// </summary>
public class PlasmaBuildUIModule : ModuleRules
{
    public PlasmaBuildUIModule(BuildContext context) : base(context)
    {
        Type = ModuleType.Runtime;
        SourceDirectory = "Source/PlasmaBuildUI";
        PCHUsage = PCHUsage.NoPCHs;

        if (context.Platform != TargetPlatform.Windows || context.Architecture == TargetArchitecture.X86)
        {
            Enabled = false;
            DisabledReason = "The Workbench uses PlasmaUI's Windows DirectX 12 backend.";
            return;
        }

        PrivateIncludePaths.Add("Private");

        // The Windows subsystem looks for WinMain unless the entry point is named.
        AdditionalLinkerFlags.Add("/ENTRY:mainCRTStartup");

        PrivateDependencies.Add("PlasmaBuildUIModelModule");
        PrivateDependencies.Add("UiBaseModule");
        PrivateDependencies.Add("UiCoreModule");
        PrivateDependencies.Add("UiWidgetsModule");
        PrivateDependencies.Add("UiBackendDX12Module");
        PrivateDependencies.Add("UiPlatformWin32Module");
        PrivateDependencies.Add("UiFontFreeTypeModule");
        PrivateDependencies.Add("UiAppModule");

        CStandard = CStandard.C17;
        CppStandard = CppStandard.Cpp20;
    }
}
