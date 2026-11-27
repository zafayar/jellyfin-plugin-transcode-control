using System.Diagnostics.CodeAnalysis;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.TranscodeControl.Configuration;

/// <summary>
/// Plugin configuration.
/// </summary>
[SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Required for XML/JSON configuration serialization.")]
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether the policy is active at all.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the action applied when no rule matches.
    /// </summary>
    public TranscodeAction DefaultAction { get; set; } = TranscodeAction.AllowAll;

    /// <summary>
    /// Gets or sets how the winner is chosen among matching rules of the same priority.
    /// </summary>
    public RuleResolution RuleResolution { get; set; } = RuleResolution.MostSpecific;

    /// <summary>
    /// Gets or sets a value indicating whether bitrate caps of all matching rules in the winning priority
    /// tier are combined (the lowest applies) instead of using only the winning rule's cap.
    /// </summary>
    public bool CombineBitrateCaps { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum number of simultaneous video transcodes server-wide (0 = unlimited).
    /// </summary>
    public int MaxConcurrentVideoTranscodes { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether running sessions are monitored and stopped when
    /// they transcode in violation of the policy (catches clients that bypass PlaybackInfo).
    /// </summary>
    public bool EnforceActiveSessions { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether a message is shown on the client when its playback is stopped.
    /// </summary>
    public bool NotifyClient { get; set; } = true;

    /// <summary>
    /// Gets or sets the header of the client notification.
    /// </summary>
    public string NotificationHeader { get; set; } = "Playback blocked";

    /// <summary>
    /// Gets or sets the text of the client notification.
    /// </summary>
    public string NotificationText { get; set; } = "This server does not allow transcoding for this playback. Try original quality or a client that supports this format.";

    /// <summary>
    /// Gets or sets a value indicating whether every policy decision is logged (and recorded in the history),
    /// not only blocked playback.
    /// </summary>
    public bool LogDecisions { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether logged decisions are also stored in the history database.
    /// </summary>
    public bool HistoryEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets how many days of history are kept.
    /// </summary>
    public int HistoryRetentionDays { get; set; } = 30;

    /// <summary>
    /// Gets or sets the maximum number of history rows kept.
    /// </summary>
    public int HistoryMaxRows { get; set; } = 50_000;

    /// <summary>
    /// Gets or sets the ordered list of rules. The first enabled matching rule wins.
    /// </summary>
    public TranscodeRule[] Rules { get; set; } = [];
}
