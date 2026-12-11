// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Executors.Caching;

namespace PlasmaBuild.Executors;

/// <summary>
/// Scheduling options shared by the local and hybrid executors.
/// </summary>
public sealed class ExecutionOptions
{
    /// <summary>
    /// When false (the default), no new action starts after one fails; actions already running finish.
    /// When true, every action that does not depend on a failed action still runs, so one build reports
    /// all independent failures.
    /// </summary>
    public bool KeepGoing { get; init; }

    /// <summary>
    /// Durations learned from previous builds. When set, actions are prioritised by their longest remaining
    /// chain of learned durations, and measured durations are recorded and saved after each graph.
    /// </summary>
    public ActionDurationHistory? Durations { get; init; }

    /// <summary>
    /// Build cache consulted before an out-of-date action runs and updated after it succeeds. Null disables it.
    /// </summary>
    public ActionOutputCache? Cache { get; init; }

    /// <summary>
    /// Whether the hybrid executor may use results cached by the build coordinator. False when caching is
    /// disabled for the build.
    /// </summary>
    public bool UseCoordinatorCache { get; init; } = true;
}
