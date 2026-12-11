using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Interfaces;

/// <summary>
/// Prepares translation units for a module without coupling the graph to an optimization implementation.
/// Returned paths include both generated unity files and sources that must compile individually.
/// </summary>
public interface IUnityBuildProvider
{
    IReadOnlyList<string> PrepareSources(ModuleRules module, IReadOnlyList<string> sources,
        BuildContext context, string intermediateDirectory, bool adaptive);

    /// <summary>
    /// Prepares translation units and reports warnings about them, such as names that clash when the sources of
    /// one unity file are compiled together. <paramref name="report"/> may be called from several threads.
    /// </summary>
    IReadOnlyList<string> PrepareSources(ModuleRules module, IReadOnlyList<string> sources,
        BuildContext context, string intermediateDirectory, bool adaptive, Action<GraphDiagnostic>? report) =>
        PrepareSources(module, sources, context, intermediateDirectory, adaptive);
}
