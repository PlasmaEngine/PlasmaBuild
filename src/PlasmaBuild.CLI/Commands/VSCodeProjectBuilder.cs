// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Generators;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Evaluates the rules of every configuration and detects the toolchain for <see cref="VSCodeGenerator"/>.
/// </summary>
internal static class VSCodeProjectBuilder
{
    /// <summary>
    /// Generates the VS Code settings of a workspace rule or a single target.
    /// </summary>
    /// <param name="projectRoot">Repository root holding the rule files.</param>
    /// <param name="compiledRules">Rules compiled from <paramref name="projectRoot"/>.</param>
    /// <param name="name">Name of the <c>.code-workspace</c> file.</param>
    /// <param name="context">Platform and architecture the settings describe.</param>
    /// <param name="selectTargets">Picks the targets, with their modules, from the rules of one configuration.</param>
    /// <returns>The workspace file path.</returns>
    public static Task<string> GenerateAsync(
        string projectRoot,
        CompiledRules compiledRules,
        string name,
        BuildContext context,
        Func<BuildContext, IReadOnlyList<TargetRules>, IReadOnlyList<ModuleRules>, IReadOnlyList<VSCodeTarget>> selectTargets)
    {
        var configurations = new List<VSCodeConfiguration>();
        foreach (var configuration in Enum.GetValues<BuildConfiguration>())
        {
            var configurationContext = GenerateCommand.CreateConfigurationContext(context, configuration);
            var targets = compiledRules.CreateTargetRules(configurationContext);
            var modules = compiledRules.CreateModuleRules(configurationContext);
            configurations.Add(new VSCodeConfiguration
            {
                Context = configurationContext,
                Targets = selectTargets(configurationContext, targets, modules)
            });
        }

        var generator = new VSCodeGenerator(projectRoot, DetectToolchain(context.Platform, context.Architecture));
        return generator.GenerateAsync(name, configurations);
    }

    /// <summary>
    /// Finds the compiler and, for MSVC, the Windows SDK version the build would use. Without an installed SDK the
    /// settings name no compiler and the C/C++ extension picks one.
    /// </summary>
    internal static VSCodeToolchain DetectToolchain(TargetPlatform platform, TargetArchitecture architecture)
    {
        try
        {
            var sdk = PlatformFactory.GetSDK(platform);
            var info = sdk?.Detect();
            if (sdk == null || info == null)
            {
                return new VSCodeToolchain();
            }

            var toolchain = sdk.CreateToolchain(architecture, info);
            return new VSCodeToolchain
            {
                CompilerPath = string.IsNullOrEmpty(toolchain.CompilerPath) ? null : toolchain.CompilerPath,
                WindowsSdkVersion = info.AdditionalPaths.TryGetValue("WindowsSdkVersion", out var version) && version.Length > 0
                    ? version
                    : null
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException)
        {
            return new VSCodeToolchain();
        }
    }
}
