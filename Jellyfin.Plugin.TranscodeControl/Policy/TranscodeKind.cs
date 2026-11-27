namespace Jellyfin.Plugin.TranscodeControl.Policy;

/// <summary>
/// How much work the server does to deliver a stream, ordered from cheapest to most expensive.
/// </summary>
public enum TranscodeKind
{
    /// <summary>
    /// The client plays the file as stored.
    /// </summary>
    DirectPlay = 0,

    /// <summary>
    /// Streams are copied into a different container (Jellyfin calls this "Direct Stream").
    /// </summary>
    Remux = 1,

    /// <summary>
    /// Audio is re-encoded, video (if any) is copied.
    /// </summary>
    AudioTranscode = 2,

    /// <summary>
    /// Video is re-encoded (including subtitle burn-in).
    /// </summary>
    VideoTranscode = 3,
}
