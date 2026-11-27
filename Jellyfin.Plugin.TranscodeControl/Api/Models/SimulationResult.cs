using System.Collections.Generic;

namespace Jellyfin.Plugin.TranscodeControl.Api.Models;

/// <summary>
/// The result of a simulation.
/// </summary>
public class SimulationResult
{
    /// <summary>
    /// Gets or sets the item name.
    /// </summary>
    public string? ItemName { get; set; }

    /// <summary>
    /// Gets or sets the per-source results.
    /// </summary>
    public IReadOnlyList<SimulatedSource> Sources { get; set; } = [];
}
