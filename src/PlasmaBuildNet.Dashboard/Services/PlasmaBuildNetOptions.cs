// PlasmaBuildNet Dashboard
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuildNet.Dashboard.Services;

/// <summary>
/// Configuration options for PlasmaBuildNet Dashboard.
/// </summary>
public class PlasmaBuildNetOptions
{
    /// <summary>
    /// Host of the PlasmaBuildNet coordinator.
    /// </summary>
    public string CoordinatorHost { get; set; } = "localhost";

    /// <summary>
    /// gRPC port of the PlasmaBuildNet coordinator.
    /// </summary>
    public int CoordinatorPort { get; set; } = 5051;

    /// <summary>
    /// Full address of the PlasmaBuildNet coordinator.
    /// </summary>
    public string CoordinatorAddress => $"http://{CoordinatorHost}:{CoordinatorPort}";

    /// <summary>
    /// How often to poll for metrics (in seconds).
    /// </summary>
    public int MetricsPollingIntervalSeconds { get; set; } = 5;

    /// <summary>
    /// Maximum history entries to keep.
    /// </summary>
    public int MaxHistoryEntries { get; set; } = 1000;

    /// <summary>
    /// Enable authentication for the dashboard.
    /// </summary>
    public bool EnableAuthentication { get; set; } = false;
}
