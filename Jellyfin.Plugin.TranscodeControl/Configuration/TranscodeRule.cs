using System;
using System.Diagnostics.CodeAnalysis;

namespace Jellyfin.Plugin.TranscodeControl.Configuration;

/// <summary>
/// A single policy rule. Every condition that is set must match (logical AND);
/// conditions left empty are ignored. Rules are evaluated top to bottom and the first match wins.
/// </summary>
[SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Required for XML/JSON configuration serialization.")]
public class TranscodeRule
{
    /// <summary>
    /// Gets or sets the stable identifier of the rule.
    /// </summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string Name { get; set; } = "New rule";

    /// <summary>
    /// Gets or sets a value indicating whether the rule is evaluated.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the priority. A matching rule with a higher priority always beats matching rules with a
    /// lower priority, whatever the <see cref="RuleResolution"/> strategy. Default 0.
    /// </summary>
    public int Priority { get; set; }

    /// <summary>
    /// Gets or sets the network the client must be on.
    /// </summary>
    public NetworkScope Network { get; set; } = NetworkScope.Any;

    /// <summary>
    /// Gets or sets IP addresses and/or CIDR ranges (comma or newline separated) the client IP must fall in.
    /// </summary>
    public string IpRanges { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="IpRanges"/> is an exclusion list (client must NOT be in it).
    /// </summary>
    public bool InvertIpRanges { get; set; }

    /// <summary>
    /// Gets or sets the kind of media the rule applies to.
    /// </summary>
    public MediaScope MediaType { get; set; } = MediaScope.Any;

    /// <summary>
    /// Gets or sets the minimum source file size in megabytes (inclusive).
    /// </summary>
    public double? MinFileSizeMb { get; set; }

    /// <summary>
    /// Gets or sets the maximum source file size in megabytes (inclusive).
    /// </summary>
    public double? MaxFileSizeMb { get; set; }

    /// <summary>
    /// Gets or sets the minimum source bitrate in Mbps (inclusive).
    /// </summary>
    public double? MinSourceBitrateMbps { get; set; }

    /// <summary>
    /// Gets or sets the maximum source bitrate in Mbps (inclusive).
    /// </summary>
    public double? MaxSourceBitrateMbps { get; set; }

    /// <summary>
    /// Gets or sets the minimum source video height in pixels (inclusive), e.g. 2160 for 4K.
    /// </summary>
    public int? MinVideoHeight { get; set; }

    /// <summary>
    /// Gets or sets the maximum source video height in pixels (inclusive).
    /// </summary>
    public int? MaxVideoHeight { get; set; }

    /// <summary>
    /// Gets or sets source video codecs (comma separated, e.g. "hevc,av1"). Empty matches any.
    /// </summary>
    public string VideoCodecs { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets client application / device name fragments (comma separated, case-insensitive substring match).
    /// </summary>
    public string Clients { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the users the rule applies to. Empty matches every user.
    /// </summary>
    public Guid[] UserIds { get; set; } = [];

    /// <summary>
    /// Gets or sets the libraries the rule applies to. Empty matches every library.
    /// </summary>
    public Guid[] LibraryIds { get; set; } = [];

    /// <summary>
    /// Gets or sets what the rule permits when it matches.
    /// </summary>
    public TranscodeAction Action { get; set; } = TranscodeAction.BlockAllTranscode;

    /// <summary>
    /// Gets or sets an optional streaming bitrate cap in Mbps applied to matching playback requests.
    /// </summary>
    public double? MaxStreamingBitrateMbps { get; set; }
}
