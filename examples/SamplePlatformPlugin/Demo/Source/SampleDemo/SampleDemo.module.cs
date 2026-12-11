// Demo module for the sample platform plugin.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class SampleDemoModule : ModuleRules
{
    public SampleDemoModule(BuildContext context) : base(context)
    {
        Type = ModuleType.Runtime;
        SourceDirectory = "Source/SampleDemo";
        PrivateIncludePaths.Add("Private");
        CppStandard = CppStandard.Cpp20;
    }
}
