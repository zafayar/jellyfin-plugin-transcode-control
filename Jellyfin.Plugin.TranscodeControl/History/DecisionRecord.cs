using System;
using Jellyfin.Plugin.TranscodeControl.Configuration;
using Jellyfin.Plugin.TranscodeControl.Policy;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// One row of decision history. Identical decisions close together in time are collapsed into one
/// row whose <see cref="Count"/> is incremented and <see cref="LastSeenUtc"/> moved forward.
/// </summary>
public class DecisionRecord
{
    /// <summary>Gets or sets the row id.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets when the decision was first made (UTC).</summary>
    public DateTime TimestampUtc { get; set; }

    /// <summary>Gets or sets when the decision was last repeated (UTC).</summary>
    public DateTime LastSeenUtc { get; set; }

    /// <summary>Gets or sets how many identical decisions this row represents.</summary>
    public int Count { get; set; } = 1;

    /// <summary>Gets or sets where the decision was made ("PlaybackInfo" or "Session").</summary>
    public string Stage { get; set; } = string.Empty;

    /// <summary>Gets or sets the outcome.</summary>
    public DecisionOutcome Outcome { get; set; }

    /// <summary>Gets or sets the user id.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the user name.</summary>
    public string? UserName { get; set; }

    /// <summary>Gets or sets the client application.</summary>
    public string? Client { get; set; }

    /// <summary>Gets or sets the device name.</summary>
    public string? DeviceName { get; set; }

    /// <summary>Gets or sets the device id.</summary>
    public string? DeviceId { get; set; }

    /// <summary>Gets or sets the masked client IP (e.g. 203.0.113.x).</summary>
    public string? MaskedIp { get; set; }

    /// <summary>Gets or sets a value indicating whether the client was on the local network.</summary>
    public bool IsLocal { get; set; }

    /// <summary>Gets or sets the item id.</summary>
    public Guid? ItemId { get; set; }

    /// <summary>Gets or sets the item name.</summary>
    public string? ItemName { get; set; }

    /// <summary>Gets or sets the media source (version) name.</summary>
    public string? MediaSourceName { get; set; }

    /// <summary>Gets or sets the source file size in bytes.</summary>
    public long? SizeBytes { get; set; }

    /// <summary>Gets or sets the source bitrate in bits per second.</summary>
    public int? BitrateBps { get; set; }

    /// <summary>Gets or sets the source video height.</summary>
    public int? VideoHeight { get; set; }

    /// <summary>Gets or sets the source video codec.</summary>
    public string? VideoCodec { get; set; }

    /// <summary>Gets or sets what the server would have had to do.</summary>
    public TranscodeKind Requested { get; set; }

    /// <summary>Gets or sets the most expensive delivery the policy allowed.</summary>
    public TranscodeKind MaxAllowed { get; set; }

    /// <summary>Gets or sets the winning rule id, if any.</summary>
    public Guid? RuleId { get; set; }

    /// <summary>Gets or sets the winning rule name, or <c>null</c> for the default action.</summary>
    public string? RuleName { get; set; }

    /// <summary>Gets or sets the effective action.</summary>
    public TranscodeAction Action { get; set; }

    /// <summary>Gets or sets the bitrate cap in bits per second.</summary>
    public int? BitrateCapBps { get; set; }

    /// <summary>Gets or sets why the rule was selected.</summary>
    public string? Explanation { get; set; }

    /// <summary>Gets or sets why playback was blocked, when it was.</summary>
    public string? Reason { get; set; }

    /// <summary>
    /// Gets the key used to collapse repeated identical decisions.
    /// </summary>
    internal string DedupKey => string.Join(
        '|',
        DeviceId ?? UserId.ToString("N"),
        ItemId?.ToString("N"),
        MediaSourceName,
        Stage,
        Outcome,
        Requested,
        RuleId?.ToString("N"));
}
