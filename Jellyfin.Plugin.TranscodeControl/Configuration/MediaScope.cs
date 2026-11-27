namespace Jellyfin.Plugin.TranscodeControl.Configuration;

/// <summary>
/// The kind of media a rule applies to.
/// </summary>
public enum MediaScope
{
    /// <summary>
    /// Any media.
    /// </summary>
    Any = 0,

    /// <summary>
    /// Video items only (movies, episodes, music videos, live TV ...).
    /// </summary>
    Video = 1,

    /// <summary>
    /// Audio items only.
    /// </summary>
    Audio = 2,
}
