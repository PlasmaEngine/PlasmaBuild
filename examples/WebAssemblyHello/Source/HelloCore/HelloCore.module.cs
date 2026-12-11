using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class HelloCoreModule : ModuleRules
{
    public HelloCoreModule(BuildContext context) : base(context)
    {
        Type = ModuleType.Runtime;
        SourceDirectory = "Source/HelloCore";
        PublicIncludePaths.Add("Public");
        CppStandard = CppStandard.Cpp20;
    }
}
