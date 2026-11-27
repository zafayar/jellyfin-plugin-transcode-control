namespace Jellyfin.Plugin.TranscodeControl.Configuration;

/// <summary>
/// Which side of the server's LAN definition a client must be on for a rule to match.
/// </summary>
public enum NetworkScope
{
    /// <summary>
    /// Match clients regardless of network.
    /// </summary>
    Any = 0,

    /// <summary>
    /// Match only clients inside the LAN networks configured in Jellyfin's networking settings.
    /// </summary>
    Local = 1,

    /// <summary>
    /// Match only clients outside the configured LAN networks.
    /// </summary>
    Remote = 2,
}
