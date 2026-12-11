using EnvDTE;

namespace PlasmaBuild.VisualStudio;

internal sealed class LaunchProjectInfo
{
    internal LaunchProjectInfo(
        Project buildProject,
        Project launchProject,
        string projectConfiguration,
        string projectPlatform,
        string target,
        string targetPlatform,
        string outputPath,
        bool deployWithVisualStudio,
        bool legacy)
    {
        BuildProject = buildProject;
        LaunchProject = launchProject;
        ProjectConfiguration = projectConfiguration;
        ProjectPlatform = projectPlatform;
        Target = target;
        TargetPlatform = targetPlatform;
        OutputPath = outputPath;
        DeployWithVisualStudio = deployWithVisualStudio;
        Legacy = legacy;
    }

    internal Project BuildProject { get; }
    internal Project LaunchProject { get; }
    internal string ProjectConfiguration { get; }
    internal string ProjectPlatform { get; }
    internal string Target { get; }
    internal string TargetPlatform { get; }
    internal string OutputPath { get; }
    internal bool DeployWithVisualStudio { get; }
    internal bool Legacy { get; }
}
