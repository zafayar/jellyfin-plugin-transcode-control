namespace Jellyfin.Plugin.TranscodeControl.Configuration;

/// <summary>
/// The most expensive delivery method a rule permits.
/// </summary>
public enum TranscodeAction
{
    /// <summary>
    /// Anything is permitted, including video re-encoding.
    /// </summary>
    AllowAll = 0,

    /// <summary>
    /// Video must be copied; audio may be re-encoded and the container may change.
    /// </summary>
    BlockVideoTranscode = 1,

    /// <summary>
    /// No re-encoding at all; remuxing into another container (direct stream) is still permitted.
    /// </summary>
    BlockAllTranscode = 2,

    /// <summary>
    /// The file must be played exactly as stored. Remuxing is blocked as well.
    /// </summary>
    DirectPlayOnly = 3,
}
