// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// How a target's execution defaults combine with command-line options: <see cref="TargetRules.MaxParallelActions"/>
/// caps the jobs unless <c>--jobs</c> is given, and <see cref="TargetRules.EnableDistributedBuild"/> is the default
/// for <c>--distribute</c>.
/// </summary>
public static class TargetExecutionDefaults
{
    /// <summary>
    /// The number of parallel jobs, or null for the executor's default (one per processor).
    /// </summary>
    /// <param name="requestedJobs">The <c>--jobs</c> value, or null when it was not given.</param>
    /// <param name="target">The target being built.</param>
    /// <param name="processorCount">Processors available; the target's cap never raises the job count above it.</param>
    public static int? ResolveParallelJobs(int? requestedJobs, TargetRules target, int processorCount)
    {
        if (requestedJobs.HasValue || target.MaxParallelActions is not { } cap)
        {
            return requestedJobs;
        }

        return Math.Clamp(cap, 1, Math.Max(1, processorCount));
    }

    /// <summary>
    /// Whether the build is distributed.
    /// </summary>
    /// <param name="requested">The <c>--distribute</c> value, or null when it was not given.</param>
    /// <param name="target">The target being built.</param>
    public static bool ResolveDistributedBuild(bool? requested, TargetRules target) =>
        requested ?? target.EnableDistributedBuild;
}
