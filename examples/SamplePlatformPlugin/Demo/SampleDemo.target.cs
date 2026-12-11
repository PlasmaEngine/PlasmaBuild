// Demo target for the sample platform plugin. Build the plugin first; it installs itself in
// Platforms/SampleDevice/PlasmaBuild, where PlasmaBuild finds it.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class SampleDemoTarget : TargetRules
{
    public SampleDemoTarget(BuildContext context) : base(context)
    {
        Type = TargetType.Executable;

        // Plugin platforms are opt-in.
        SupportedPlatforms.Add(TargetPlatform.FromName("SampleDevice"));

        ExtraModules.Add("SampleDemoModule");

        // Packagers receive the data folders as package inputs: changing a file packages again.
        Packaging.DataDirectories.Add("Data");
    }
}
