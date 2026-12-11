// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

public abstract partial class TargetRules
{
    private readonly List<InferredTargetDependency> _inferredTargetDependencies = [];

    /// <summary>
    /// Whether target dependencies are added automatically from module dependencies: when a module this target
    /// builds depends on a module that a library target (shared or static) builds, that library target is added to
    /// <see cref="TargetDependencies"/>. Explicit dependencies keep working. Set to false to list every target
    /// dependency by hand.
    /// </summary>
    /// <remarks>
    /// This also applies to a target that names no target dependencies. Such a target compiles every module it uses
    /// into itself; once a library target is inferred, it imports that library's modules instead. Set this to false
    /// on a target that must keep compiling them itself.
    /// </remarks>
    public bool InferTargetDependencies { get; set; } = true;

    /// <summary>
    /// The target dependencies that were added automatically (see <see cref="InferTargetDependencies"/>), with the
    /// module dependency that caused each one.
    /// </summary>
    public IReadOnlyList<InferredTargetDependency> InferredTargetDependencies => _inferredTargetDependencies;

    internal void AddInferredTargetDependency(InferredTargetDependency dependency)
    {
        _inferredTargetDependencies.Add(dependency);
        TargetDependencies.Add(dependency.TargetName);
    }
}

/// <summary>
/// A target dependency added because a module built by the dependent target depends on a module the target builds.
/// </summary>
/// <param name="TargetName">Name of the library target that builds <paramref name="Module"/>.</param>
/// <param name="DependentModule">Module built by the dependent target.</param>
/// <param name="Module">Module that <paramref name="DependentModule"/> depends on.</param>
public sealed record InferredTargetDependency(string TargetName, string DependentModule, string Module)
{
    /// <summary>
    /// Why the dependency was added, for diagnostics.
    /// </summary>
    public string Reason => $"module '{DependentModule}' depends on '{Module}'";
}
