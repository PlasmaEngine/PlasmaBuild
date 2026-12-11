using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;

namespace PlasmaBuild.VisualStudio;

internal sealed class LaunchProjectResolver
{
    private const int SupportedIntegrationVersion = 1;
    internal LaunchResolution Resolve(DTE2 dte)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (dte.Solution is null || !dte.Solution.IsOpen)
        {
            return LaunchResolution.NotPlasmaBuild();
        }

        var solutionBuild = (SolutionBuild2)dte.Solution.SolutionBuild;
        var activeSolutionConfiguration = solutionBuild.ActiveConfiguration;
        if (activeSolutionConfiguration is null)
        {
            return LaunchResolution.NotPlasmaBuild();
        }

        var solutionConfiguration = activeSolutionConfiguration.Name;
        var solutionPlatform = ((SolutionConfiguration2)activeSolutionConfiguration).PlatformName;
        var projects = EnumerateProjects(dte.Solution.Projects).ToList();
        var candidates = new List<Candidate>();

        foreach (var project in projects)
        {
            var candidate = TryReadCandidate(project, solutionConfiguration, solutionPlatform, dte.Solution.FullName);
            if (candidate is not null)
            {
                candidates.Add(candidate);
            }
        }

        var unknown = candidates.FirstOrDefault(candidate =>
            candidate.IntegrationVersion > SupportedIntegrationVersion &&
            LauncherSelectionRules.Matches(solutionConfiguration, solutionPlatform, candidate.Target, candidate.SolutionPlatform));
        if (unknown is not null)
        {
            return LaunchResolution.Error(
                "PBVS1006",
                $"Project '{unknown.Project.Name}' requires PlasmaBuild Visual Studio integration version {unknown.IntegrationVersion}. Update the extension.");
        }

        var selected = candidates.FirstOrDefault(candidate =>
            candidate.Role.Equals("Launcher", StringComparison.OrdinalIgnoreCase) &&
            candidate.IntegrationVersion == SupportedIntegrationVersion &&
            LauncherSelectionRules.Matches(solutionConfiguration, solutionPlatform, candidate.Target, candidate.SolutionPlatform));

        if (selected is not null)
        {
            return LaunchResolution.Success(CreateProjectInfo(selected, selected, selected.DeployWithVisualStudio, legacy: false));
        }

        var legacyBuild = candidates.FirstOrDefault(candidate =>
            candidate.LegacyRole?.Equals("Build", StringComparison.OrdinalIgnoreCase) == true &&
            LauncherSelectionRules.Matches(solutionConfiguration, solutionPlatform, candidate.Target, candidate.SolutionPlatform));

        if (legacyBuild is null)
        {
            return candidates.Count == 0
                ? LaunchResolution.NotPlasmaBuild()
                : LaunchResolution.Error(
                    "PBVS1001",
                    $"No PlasmaBuild launcher matches '{solutionConfiguration}|{solutionPlatform}'. Regenerate the solution.");
        }

        // A Deploy project beside the Build project means Visual Studio deploys the target and launches its package.
        var legacyDeployIndex = LaunchMetadataRules.FindLegacyDeployProject(
            candidates.Select(candidate => (candidate.Target, candidate.SolutionPlatform, candidate.LegacyRole)).ToList(),
            legacyBuild.Target,
            legacyBuild.SolutionPlatform);
        var legacyLaunch = legacyDeployIndex >= 0 ? candidates[legacyDeployIndex] : legacyBuild;

        if (string.IsNullOrWhiteSpace(legacyLaunch.OutputPath))
        {
            return LaunchResolution.Error(
                "PBVS1006",
                $"Legacy launcher '{legacyLaunch.Project.Name}' does not declare an output. Regenerate the solution.");
        }

        return LaunchResolution.Success(CreateProjectInfo(legacyBuild, legacyLaunch, legacyDeployIndex >= 0, legacy: true));
    }

    private static LaunchProjectInfo CreateProjectInfo(Candidate build, Candidate launch, bool deployWithVisualStudio, bool legacy)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return new LaunchProjectInfo(
            build.Project,
            launch.Project,
            build.ProjectConfiguration,
            build.ProjectPlatform,
            build.Target,
            build.TargetPlatform,
            launch.OutputPath,
            deployWithVisualStudio,
            legacy);
    }

    private static Candidate? TryReadCandidate(
        Project project,
        string solutionConfiguration,
        string solutionPlatform,
        string solutionPath)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        var projectPath = project.FullName;
        if (string.IsNullOrWhiteSpace(projectPath) ||
            !projectPath.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(projectPath))
        {
            return null;
        }

        XDocument document;
        try
        {
            document = XDocument.Load(projectPath);
        }
        catch
        {
            return null;
        }

        var root = document.Root;
        if (root is null)
        {
            return null;
        }

        var ns = root.Name.Namespace;
        string Global(string name) => root
            .Elements(ns + "PropertyGroup")
            .Where(group => string.Equals((string?)group.Attribute("Label"), "Globals", StringComparison.OrdinalIgnoreCase))
            .Elements(ns + name)
            .Select(element => element.Value.Trim())
            .FirstOrDefault() ?? string.Empty;

        var reportedConfiguration = GetActiveProjectConfiguration(project, solutionConfiguration, solutionPlatform);
        var declaredConfigurations = root
            .Elements(ns + "ItemGroup")
            .Where(group => string.Equals((string?)group.Attribute("Label"), "ProjectConfigurations", StringComparison.OrdinalIgnoreCase))
            .Elements(ns + "ProjectConfiguration")
            .Select(configuration => ParseProjectConfiguration((string?)configuration.Attribute("Include")))
            .Where(configuration => !string.IsNullOrWhiteSpace(configuration.Configuration))
            .ToList();
        var activeConfiguration = ProjectConfigurationSelectionRules.Select(
            reportedConfiguration.Configuration,
            reportedConfiguration.Platform,
            solutionConfiguration,
            solutionPlatform,
            declaredConfigurations);
        string Conditional(string name) => LauncherProjectMetadataReader.ReadConditionalProperty(
            root,
            activeConfiguration.Configuration,
            activeConfiguration.Platform,
            name);

        var versionText = Global("PlasmaBuildIntegrationVersion");
        if (!string.IsNullOrWhiteSpace(versionText))
        {
            var version = LauncherSelectionRules.ParseIntegrationMajor(versionText);

            var target = Global("PlasmaBuildTarget");
            var targetPlatform = Global("PlasmaBuildTargetPlatform");
            var declaredSolutionPlatform = Global("PlasmaBuildSolutionPlatform");
            var output = Conditional("PlasmaBuildOutput");
            if (string.IsNullOrWhiteSpace(output))
            {
                output = Conditional("NMakeOutput");
            }

            return new Candidate(
                project,
                version,
                Global("PlasmaBuildProjectRole"),
                target,
                targetPlatform,
                declaredSolutionPlatform,
                ExpandPath(output, projectPath, solutionPath),
                LaunchMetadataRules.DeploysWithVisualStudio(Global("PlasmaBuildDeployWithVisualStudio")),
                activeConfiguration.Configuration,
                activeConfiguration.Platform,
                null);
        }

        if (!LauncherSelectionRules.TryParseLegacyProjectName(
                Path.GetFileNameWithoutExtension(projectPath),
                out var legacyTarget,
                out var legacyPlatform,
                out var legacyRole))
        {
            return null;
        }

        var buildCommand = Conditional("NMakeBuildCommandLine");
        if (string.IsNullOrWhiteSpace(buildCommand) ||
            (buildCommand.IndexOf("plasmabuild", StringComparison.OrdinalIgnoreCase) < 0 &&
             buildCommand.IndexOf("$(PlasmaBuildCommand)", StringComparison.OrdinalIgnoreCase) < 0))
        {
            return null;
        }

        var targetPlatformName = LaunchMetadataRules.GetPlatformName(legacyPlatform);
        var outputPath = Conditional("PackagePath");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            outputPath = Conditional("NMakeOutput");
        }

        return new Candidate(
            project,
            0,
            string.Empty,
            legacyTarget,
            targetPlatformName,
            legacyPlatform,
            ExpandPath(outputPath, projectPath, solutionPath),
            false,
            activeConfiguration.Configuration,
            activeConfiguration.Platform,
            legacyRole);
    }

    private static (string Configuration, string Platform) GetActiveProjectConfiguration(
        Project project,
        string solutionConfiguration,
        string solutionPlatform)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        try
        {
            var active = project.ConfigurationManager?.ActiveConfiguration;
            if (active is not null)
            {
                return (active.ConfigurationName, active.PlatformName);
            }
        }
        catch
        {
            // Some unloaded or legacy project systems do not expose ConfigurationManager.
        }

        var separator = solutionConfiguration.LastIndexOf('-');
        var configuration = separator >= 0 ? solutionConfiguration.Substring(separator + 1) : solutionConfiguration;
        return (configuration, LaunchMetadataRules.GetProjectPlatform(solutionPlatform));
    }

    private static (string Configuration, string Platform) ParseProjectConfiguration(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return (string.Empty, string.Empty);
        }

        var configurationValue = value!;
        var separator = configurationValue.IndexOf('|');
        return separator > 0 && separator < configurationValue.Length - 1
            ? (configurationValue.Substring(0, separator), configurationValue.Substring(separator + 1))
            : (string.Empty, string.Empty);
    }

    private static string ExpandPath(string path, string projectPath, string solutionPath)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var solutionDirectory = Path.GetDirectoryName(solutionPath) ?? string.Empty;
        var projectDirectory = Path.GetDirectoryName(projectPath) ?? string.Empty;
        var expanded = path
            .Replace("$(SolutionDir)", EnsureTrailingSeparator(solutionDirectory))
            .Replace("$(ProjectDir)", EnsureTrailingSeparator(projectDirectory));
        return Path.GetFullPath(expanded);
    }

    private static string EnsureTrailingSeparator(string path)
    {
        return path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            ? path
            : path + Path.DirectorySeparatorChar;
    }

    private static IEnumerable<Project> EnumerateProjects(Projects projects)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        foreach (Project project in projects)
        {
            foreach (var nested in EnumerateProject(project))
            {
                yield return nested;
            }
        }
    }

    private static IEnumerable<Project> EnumerateProject(Project project)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (!string.IsNullOrWhiteSpace(project.FullName))
        {
            yield return project;
        }

        if (project.ProjectItems is null)
        {
            yield break;
        }

        foreach (ProjectItem item in project.ProjectItems)
        {
            if (item.SubProject is null)
            {
                continue;
            }

            foreach (var nested in EnumerateProject(item.SubProject))
            {
                yield return nested;
            }
        }
    }

    private sealed class Candidate
    {
        internal Candidate(
            Project project,
            int integrationVersion,
            string role,
            string target,
            string targetPlatform,
            string solutionPlatform,
            string outputPath,
            bool deployWithVisualStudio,
            string projectConfiguration,
            string projectPlatform,
            string? legacyRole)
        {
            Project = project;
            IntegrationVersion = integrationVersion;
            Role = role;
            Target = target;
            TargetPlatform = targetPlatform;
            SolutionPlatform = solutionPlatform;
            OutputPath = outputPath;
            DeployWithVisualStudio = deployWithVisualStudio;
            ProjectConfiguration = projectConfiguration;
            ProjectPlatform = projectPlatform;
            LegacyRole = legacyRole;
        }

        internal Project Project { get; }
        internal int IntegrationVersion { get; }
        internal string Role { get; }
        internal string Target { get; }
        internal string TargetPlatform { get; }
        internal string SolutionPlatform { get; }
        internal string OutputPath { get; }
        internal bool DeployWithVisualStudio { get; }
        internal string ProjectConfiguration { get; }
        internal string ProjectPlatform { get; }
        internal string? LegacyRole { get; }
    }
}
