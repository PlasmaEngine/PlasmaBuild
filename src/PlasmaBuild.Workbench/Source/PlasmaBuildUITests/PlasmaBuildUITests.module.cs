using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class PlasmaBuildUITestsModule : ModuleRules
{
    public PlasmaBuildUITestsModule(BuildContext context) : base(context)
    {
        Type = ModuleType.Test;
        SourceDirectory = "Source/PlasmaBuildUITests";
        PCHUsage = PCHUsage.NoPCHs;

        if (context.Platform != TargetPlatform.Windows || context.Architecture == TargetArchitecture.X86)
        {
            Enabled = false;
            DisabledReason = "The Workbench is built for Windows x64 and ARM64.";
            return;
        }

        PrivateDependencies.Add("UiTestModule");
        PrivateDependencies.Add("UiBaseModule");
        PrivateDependencies.Add("PlasmaBuildUIModelModule");

        CStandard = CStandard.C17;
        CppStandard = CppStandard.Cpp20;
    }
}
