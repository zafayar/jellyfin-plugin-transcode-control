using System;
using System.Collections.Generic;
using System.Net;
using Jellyfin.Plugin.TranscodeControl.Configuration;

namespace Jellyfin.Plugin.TranscodeControl.Policy;

/// <summary>
/// Everything the rule engine knows about one playback attempt. Deliberately free of Jellyfin
/// server types so the engine can be unit tested in isolation.
/// </summary>
public sealed record PlaybackContext
{
    /// <summary>
    /// Gets the client IP address (already normalized for reverse proxies by Jellyfin).
    /// </summary>
    public IPAddress? RemoteIp { get; init; }

    /// <summary>
    /// Gets a value indicating whether the client is inside the server's configured LAN networks.
    /// </summary>
    public bool IsLocal { get; init; }

    /// <summary>
    /// Gets the id of the user requesting playback.
    /// </summary>
    public Guid UserId { get; init; }

    /// <summary>
    /// Gets the user name (for logging only).
    /// </summary>
    public string? UserName { get; init; }

    /// <summary>
    /// Gets the client application name, e.g. "Jellyfin Web".
    /// </summary>
    public string? Client { get; init; }

    /// <summary>
    /// Gets the device name.
    /// </summary>
    public string? DeviceName { get; init; }

    /// <summary>
    /// Gets the device id.
    /// </summary>
    public string? DeviceId { get; init; }

    /// <summary>
    /// Gets the item name (for logging only).
    /// </summary>
    public string? ItemName { get; init; }

    /// <summary>
    /// Gets the item id, when known (for history only).
    /// </summary>
    public Guid? ItemId { get; init; }

    /// <summary>
    /// Gets the media source (version) name, when known (for history only).
    /// </summary>
    public string? MediaSourceName { get; init; }

    /// <summary>
    /// Gets the kind of media being played. <see cref="MediaScope.Any"/> means unknown.
    /// </summary>
    public MediaScope MediaKind { get; init; } = MediaScope.Any;

    /// <summary>
    /// Gets the ids of the libraries (collection folders) that contain the item.
    /// </summary>
    public IReadOnlyCollection<Guid> LibraryIds { get; init; } = [];

    /// <summary>
    /// Gets the source file size in bytes.
    /// </summary>
    public long? SizeBytes { get; init; }

    /// <summary>
    /// Gets the source container bitrate in bits per second.
    /// </summary>
    public int? BitrateBps { get; init; }

    /// <summary>
    /// Gets the height in pixels of the primary video stream.
    /// </summary>
    public int? VideoHeight { get; init; }

    /// <summary>
    /// Gets the codec of the primary video stream, e.g. "hevc".
    /// </summary>
    public string? VideoCodec { get; init; }
}
