using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Jellyfin.Plugin.TranscodeControl.Configuration;
using Jellyfin.Plugin.TranscodeControl.Policy;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;
using JellyfinMediaType = Jellyfin.Data.Enums.MediaType;

namespace Jellyfin.Plugin.TranscodeControl.Services;

/// <summary>
/// Builds <see cref="PlaybackContext"/> instances from Jellyfin server objects.
/// </summary>
public class PlaybackContextFactory
{
    private readonly INetworkManager _networkManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly ILogger<PlaybackContextFactory> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaybackContextFactory"/> class.
    /// </summary>
    /// <param name="networkManager">The network manager.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="mediaSourceManager">The media source manager.</param>
    /// <param name="logger">The logger.</param>
    public PlaybackContextFactory(
        INetworkManager networkManager,
        ILibraryManager libraryManager,
        IMediaSourceManager mediaSourceManager,
        ILogger<PlaybackContextFactory> logger)
    {
        _networkManager = networkManager;
        _libraryManager = libraryManager;
        _mediaSourceManager = mediaSourceManager;
        _logger = logger;
    }

    /// <summary>
    /// Looks up an item by id.
    /// </summary>
    /// <param name="itemId">The item id.</param>
    /// <returns>The item, or <c>null</c>.</returns>
    public BaseItem? GetItem(Guid itemId) => itemId == Guid.Empty ? null : _libraryManager.GetItemById(itemId);

    /// <summary>
    /// Gets the static (on-disk) media sources of an item, without opening live streams.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The media sources.</returns>
    public IReadOnlyList<MediaSourceInfo> GetStaticMediaSources(BaseItem item)
    {
        try
        {
            return _mediaSourceManager.GetStaticMediaSources(item, false);
        }
#pragma warning disable CA1031 // A failed lookup must never break playback.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _logger.LogDebug(ex, "Could not get media sources for {ItemId}", item.Id);
            return [];
        }
    }

    /// <summary>
    /// Builds a context for one media source.
    /// </summary>
    /// <param name="requester">Who is asking.</param>
    /// <param name="item">The item, when known.</param>
    /// <param name="source">The media source, when known.</param>
    /// <returns>The context.</returns>
    public PlaybackContext Create(PlaybackRequester requester, BaseItem? item, MediaSourceInfo? source)
    {
        ArgumentNullException.ThrowIfNull(requester);

        var ip = requester.RemoteIp is null ? null : IpRangeMatcher.Normalize(requester.RemoteIp);
        var video = source?.MediaStreams?.FirstOrDefault(s => s.Type == MediaStreamType.Video);

        return new PlaybackContext
        {
            RemoteIp = ip,
            IsLocal = ip is not null && _networkManager.IsInLocalNetwork(ip),
            UserId = requester.UserId,
            UserName = requester.UserName,
            Client = requester.Client,
            DeviceName = requester.DeviceName,
            DeviceId = requester.DeviceId,
            ItemName = item?.Name ?? source?.Name,
            ItemId = item?.Id,
            MediaSourceName = source?.Name,
            MediaKind = GetMediaKind(item, video),
            LibraryIds = GetLibraryIds(item),
            SizeBytes = source?.Size ?? item?.Size,
            BitrateBps = source?.Bitrate,
            VideoHeight = video?.Height,
            VideoCodec = video?.Codec,
        };
    }

    private static MediaScope GetMediaKind(BaseItem? item, MediaStream? video)
    {
        return item?.MediaType switch
        {
            JellyfinMediaType.Video => MediaScope.Video,
            JellyfinMediaType.Audio => MediaScope.Audio,
            _ => video is null ? MediaScope.Any : MediaScope.Video,
        };
    }

    private Guid[] GetLibraryIds(BaseItem? item)
    {
        if (item is null)
        {
            return [];
        }

        try
        {
            return _libraryManager.GetCollectionFolders(item).Select(f => f.Id).ToArray();
        }
#pragma warning disable CA1031 // A failed lookup must never break playback.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _logger.LogDebug(ex, "Could not resolve libraries for {ItemId}", item.Id);
            return [];
        }
    }
}
