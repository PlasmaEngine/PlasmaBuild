using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

/// <summary>
/// Headless tests of the Workbench's data layer. No window is opened. Run with -noGui -noSave -run -close -nocolor.
/// </summary>
public class PlasmaBuildUITestsTarget : TargetRules
{
    public PlasmaBuildUITestsTarget(BuildContext context) : base(context)
    {
        Type = TargetType.Executable;

        SupportedPlatforms.Clear();
        SupportedPlatforms.Add(TargetPlatform.Windows);

        UsePCHFiles = false;
        UseUnityBuild = false;
        UseAdaptiveUnityBuild = false;
        GenerateDebugInfo = true;
        UseIncrementalLinking = Context.Configuration is BuildConfiguration.Debug or BuildConfiguration.Development;

        TargetDependencies.Add("UiTest");
        TargetDependencies.Add("UiBase");

        ExtraModules.Add("PlasmaBuildUITestsModule");
    }
}
