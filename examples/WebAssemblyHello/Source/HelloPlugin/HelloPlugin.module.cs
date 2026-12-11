using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class HelloPluginModule : ModuleRules
{
    public HelloPluginModule(BuildContext context) : base(context)
    {
        Type = ModuleType.Runtime;
        SourceDirectory = "Source/HelloPlugin";
        PublicDependencies.Add("HelloCoreModule");
        CppStandard = CppStandard.Cpp20;
    }
}
