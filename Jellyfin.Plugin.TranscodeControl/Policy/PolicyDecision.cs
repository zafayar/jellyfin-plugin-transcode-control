using System.Collections.Generic;
using Jellyfin.Plugin.TranscodeControl.Configuration;

namespace Jellyfin.Plugin.TranscodeControl.Policy;

/// <summary>
/// The outcome of matching a <see cref="PlaybackContext"/> against the configured rules.
/// </summary>
/// <param name="MatchedRule">The winning rule, or <c>null</c> when the default action applies.</param>
/// <param name="Action">The effective action.</param>
/// <param name="BitrateCapBps">An optional streaming bitrate cap in bits per second.</param>
public sealed record PolicyDecision(TranscodeRule? MatchedRule, TranscodeAction Action, int? BitrateCapBps)
{
    /// <summary>
    /// Gets a human readable explanation of why this decision was reached.
    /// </summary>
    public string Explanation { get; init; } = string.Empty;

    /// <summary>
    /// Gets how every rule fared, in list order.
    /// </summary>
    public IReadOnlyList<RuleCandidate> Candidates { get; init; } = [];

    /// <summary>
    /// Gets the most expensive <see cref="TranscodeKind"/> the action permits.
    /// </summary>
    public TranscodeKind MaxAllowedKind => Action switch
    {
        TranscodeAction.AllowAll => TranscodeKind.VideoTranscode,
        TranscodeAction.BlockVideoTranscode => TranscodeKind.AudioTranscode,
        TranscodeAction.BlockAllTranscode => TranscodeKind.Remux,
        _ => TranscodeKind.DirectPlay,
    };

    /// <summary>
    /// Gets a human readable name of what produced this decision.
    /// </summary>
    public string Source => MatchedRule is null ? "default action" : $"rule '{MatchedRule.Name}'";
}
