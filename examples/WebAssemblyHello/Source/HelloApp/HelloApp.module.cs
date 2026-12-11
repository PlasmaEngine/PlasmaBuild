using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class HelloAppModule : ModuleRules
{
    public HelloAppModule(BuildContext context) : base(context)
    {
        Type = ModuleType.Runtime;
        SourceDirectory = "Source/HelloApp";
        PrivateDependencies.Add("HelloCoreModule");
        CppStandard = CppStandard.Cpp20;
    }
}
