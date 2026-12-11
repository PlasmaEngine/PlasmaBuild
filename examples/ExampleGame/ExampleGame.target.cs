// Example Game Target for Plasma Build System
// This demonstrates how to define a target using pure C#

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class ExampleGameEditorTarget : TargetRules
{
    public ExampleGameEditorTarget(BuildContext context) : base(context)
    {
        Type = TargetType.Executable;

        // The editor is a Windows-only development executable.
        SupportedPlatforms.Clear();
        SupportedPlatforms.Add(TargetPlatform.Windows);

        // The editor owns the player as a runtime child target. Building the
        // editor for Windows builds the Windows player first, while the Android
        // player remains independently buildable from generated IDE projects.
        RuntimeTargets.Add("ExampleGamePlayer");

        // Build optimizations
        UsePCHFiles = true;
        UseUnityBuild = true;

        // Enable LTO for shipping builds
        ConfigureForConfiguration(BuildConfiguration.Shipping, () =>
        {
            EnableLTO = true;
        });

        // Editor modules to build
        ExtraModules.Add("CoreModule");
        ExtraModules.Add("EngineModule");
        ExtraModules.Add("RendererModule");
        ExtraModules.Add("GameModule");

        // Pre-build steps
        PreBuildSteps.Add(new BuildStep
        {
            Description = "Pre-build message",
            Command = "echo Building ExampleGame editor..."
        });

        // Post-build steps
        PostBuildSteps.Add(new BuildStep
        {
            Description = "Post-build message",
            Command = "echo Editor build complete!"
        });
    }
}

public class ExampleGamePlayerTarget : TargetRules
{
    public ExampleGamePlayerTarget(BuildContext context) : base(context)
    {
        Type = TargetType.Executable;

        // The player is the runtime executable and can be built independently
        // for desktop or Android.
        SupportedPlatforms.Clear();
        SupportedPlatforms.Add(TargetPlatform.Windows);
        SupportedPlatforms.Add(TargetPlatform.Android);

        UsePCHFiles = true;
        UseUnityBuild = true;

        ConfigureForConfiguration(BuildConfiguration.Shipping, () =>
        {
            EnableLTO = true;
        });

        ExtraModules.Add("CoreModule");
        ExtraModules.Add("EngineModule");
        ExtraModules.Add("RendererModule");
        ExtraModules.Add("GameModule");

        ConfigureForPlatform(TargetPlatform.Android, () =>
        {
            OutputName = "ExampleGamePlayer";
            GlobalDefinitions.Add("EXAMPLEGAME_ANDROID_PLAYER=1");
        });
    }
}

public class ExampleGameTarget : ExampleGameEditorTarget
{
    public ExampleGameTarget(BuildContext context) : base(context)
    {
    }
}
