namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// What happened as a result of a policy decision.
/// </summary>
public enum DecisionOutcome
{
    /// <summary>
    /// Playback was allowed as requested.
    /// </summary>
    Allowed = 0,

    /// <summary>
    /// Playback was allowed with a streaming bitrate cap.
    /// </summary>
    Capped = 1,

    /// <summary>
    /// The requested delivery was refused when playback was negotiated.
    /// </summary>
    Blocked = 2,

    /// <summary>
    /// A running session was stopped by the enforcer.
    /// </summary>
    Stopped = 3,
}
