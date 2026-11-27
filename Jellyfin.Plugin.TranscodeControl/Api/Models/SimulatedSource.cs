using System.Collections.Generic;
using Jellyfin.Plugin.TranscodeControl.Configuration;
using Jellyfin.Plugin.TranscodeControl.Policy;

namespace Jellyfin.Plugin.TranscodeControl.Api.Models;

/// <summary>
/// The simulated decision for one media source.
/// </summary>
public class SimulatedSource
{
    /// <summary>
    /// Gets or sets the media source name.
    /// </summary>
    public string? MediaSourceName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the IP counts as local.
    /// </summary>
    public bool IsLocal { get; set; }

    /// <summary>
    /// Gets or sets the media kind.
    /// </summary>
    public MediaScope MediaKind { get; set; }

    /// <summary>
    /// Gets or sets the file size in MB.
    /// </summary>
    public double? SizeMb { get; set; }

    /// <summary>
    /// Gets or sets the bitrate in Mbps.
    /// </summary>
    public double? BitrateMbps { get; set; }

    /// <summary>
    /// Gets or sets the video height.
    /// </summary>
    public int? VideoHeight { get; set; }

    /// <summary>
    /// Gets or sets the video codec.
    /// </summary>
    public string? VideoCodec { get; set; }

    /// <summary>
    /// Gets or sets the matched rule name, or <c>null</c> for the default action.
    /// </summary>
    public string? MatchedRule { get; set; }

    /// <summary>
    /// Gets or sets the effective action.
    /// </summary>
    public TranscodeAction Action { get; set; }

    /// <summary>
    /// Gets or sets the most expensive permitted delivery.
    /// </summary>
    public TranscodeKind MaxAllowed { get; set; }

    /// <summary>
    /// Gets or sets the bitrate cap in Mbps.
    /// </summary>
    public double? BitrateCapMbps { get; set; }

    /// <summary>
    /// Gets or sets why the decision was reached.
    /// </summary>
    public string Explanation { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets how every rule fared, in list order.
    /// </summary>
    public IReadOnlyList<SimulatedRule> Rules { get; set; } = [];
}
