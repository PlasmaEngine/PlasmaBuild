using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

/// <summary>
/// The Workbench's data layer: finding and running the CLI, reading its JSON and event output, build state, history
/// and settings. It uses PlasmaUI's UiBase only, so the headless tests cover it without a window.
/// </summary>
public class PlasmaBuildUIModelModule : ModuleRules
{
    public PlasmaBuildUIModelModule(BuildContext context) : base(context)
    {
        Type = ModuleType.Runtime;
        SourceDirectory = "Source/PlasmaBuildUIModel";
        PCHUsage = PCHUsage.NoPCHs;

        if (context.Platform != TargetPlatform.Windows || context.Architecture == TargetArchitecture.X86)
        {
            Enabled = false;
            DisabledReason = "The Workbench is built for Windows x64 and ARM64.";
            return;
        }

        PublicIncludePaths.Add("..");
        PublicDependencies.Add("UiBaseModule");

        // Bcrypt hashes project paths the way the Qt Workbench keyed its settings; Advapi32 reads them from the registry.
        PublicSystemLibraries.Add("bcrypt");
        PublicSystemLibraries.Add("advapi32");

        CStandard = CStandard.C17;
        CppStandard = CppStandard.Cpp20;
    }
}
