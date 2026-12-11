using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class TriangleModule : ModuleRules
{
    public TriangleModule(BuildContext context) : base(context)
    {
        Type = ModuleType.Runtime;
        SourceDirectory = "Source/Triangle";
        CppStandard = CppStandard.Cpp20;
        EnableExceptions = false;
    }
}
