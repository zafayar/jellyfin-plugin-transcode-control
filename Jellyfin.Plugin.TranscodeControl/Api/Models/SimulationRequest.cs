using System;

namespace Jellyfin.Plugin.TranscodeControl.Api.Models;

/// <summary>
/// A request to evaluate the rules for a hypothetical playback.
/// </summary>
public class SimulationRequest
{
    /// <summary>
    /// Gets or sets the client IP address.
    /// </summary>
    public string? IpAddress { get; set; }

    /// <summary>
    /// Gets or sets the user id.
    /// </summary>
    public Guid? UserId { get; set; }

    /// <summary>
    /// Gets or sets the client / device name.
    /// </summary>
    public string? Client { get; set; }

    /// <summary>
    /// Gets or sets the item id.
    /// </summary>
    public Guid? ItemId { get; set; }
}
