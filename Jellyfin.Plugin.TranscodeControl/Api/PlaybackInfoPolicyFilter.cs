using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.TranscodeControl.Policy;
using Jellyfin.Plugin.TranscodeControl.Services;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.MediaInfo;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TranscodeControl.Api;

/// <summary>
/// MVC action filter wrapped around Jellyfin's PlaybackInfo and LiveStreams/Open endpoints.
/// <para>
/// Before the action it applies bitrate caps; after the action (once the server has decided how each
/// media source would be delivered) it removes transcoding URLs the policy does not allow. Clients then
/// either direct play / direct stream, or receive a <see cref="PlaybackErrorCode.NotAllowed"/> error.
/// </para>
/// </summary>
public class PlaybackInfoPolicyFilter : IAsyncActionFilter
{
    private const string MediaInfoController = "MediaInfo";
    private const string PostedPlaybackInfoAction = "GetPostedPlaybackInfo";

    private static readonly HashSet<string> _actions = new(StringComparer.Ordinal)
    {
        "GetPlaybackInfo",
        PostedPlaybackInfoAction,
        "OpenLiveStream",
    };

    private readonly TranscodePolicyService _policy;
    private readonly PlaybackContextFactory _contextFactory;
    private readonly IAuthorizationContext _authorizationContext;
    private readonly ILogger<PlaybackInfoPolicyFilter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaybackInfoPolicyFilter"/> class.
    /// </summary>
    /// <param name="policy">The policy service.</param>
    /// <param name="contextFactory">The context factory.</param>
    /// <param name="authorizationContext">The authorization context.</param>
    /// <param name="logger">The logger.</param>
    public PlaybackInfoPolicyFilter(
        TranscodePolicyService policy,
        PlaybackContextFactory contextFactory,
        IAuthorizationContext authorizationContext,
        ILogger<PlaybackInfoPolicyFilter> logger)
    {
        _policy = policy;
        _contextFactory = contextFactory;
        _authorizationContext = authorizationContext;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (!_policy.IsEnabled
            || context.ActionDescriptor is not ControllerActionDescriptor descriptor
            || !string.Equals(descriptor.ControllerName, MediaInfoController, StringComparison.Ordinal)
            || !_actions.Contains(descriptor.ActionName))
        {
            await next().ConfigureAwait(false);
            return;
        }

        PlaybackRequester requester;
        BaseItem? item;
        try
        {
            var auth = await _authorizationContext.GetAuthorizationInfo(context.HttpContext).ConfigureAwait(false);
            requester = new PlaybackRequester(
                context.HttpContext.GetNormalizedRemoteIP(),
                auth.User?.Id ?? Guid.Empty,
                auth.User?.Username,
                auth.Client,
                auth.Device,
                auth.DeviceId);
            item = context.ActionArguments.TryGetValue("itemId", out var raw) && raw is Guid itemId ? _contextFactory.GetItem(itemId) : null;

            if (string.Equals(descriptor.ActionName, PostedPlaybackInfoAction, StringComparison.Ordinal) && item is not null)
            {
                ApplyBitrateCap(context, requester, item);
            }
        }
#pragma warning disable CA1031 // The policy must never take playback down with it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _logger.LogError(ex, "Transcode Control failed to prepare policy for {Action}; request passed through unchanged", descriptor.ActionName);
            await next().ConfigureAwait(false);
            return;
        }

        var executed = await next().ConfigureAwait(false);

        try
        {
            switch ((executed.Result as ObjectResult)?.Value)
            {
                case PlaybackInfoResponse response when response.ErrorCode is null && response.MediaSources is { Count: > 0 }:
                    if (ApplyPolicy(response.MediaSources, requester, item))
                    {
                        response.ErrorCode = PlaybackErrorCode.NotAllowed;
                    }

                    break;
                case LiveStreamResponse { MediaSource: not null } live:
                    ApplyPolicy([live.MediaSource], requester, item);
                    break;
            }
        }
#pragma warning disable CA1031
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _logger.LogError(ex, "Transcode Control failed to apply policy to {Action} response", descriptor.ActionName);
        }
    }

    /// <summary>
    /// Removes delivery options the policy forbids.
    /// </summary>
    /// <returns><c>true</c> when something was removed and no playable source is left.</returns>
    private bool ApplyPolicy(IReadOnlyList<MediaSourceInfo> sources, PlaybackRequester requester, BaseItem? item)
    {
        bool stripped = false;
        foreach (var source in sources)
        {
            var playbackContext = _contextFactory.Create(requester, item, source);
            var kind = TranscodeClassifier.Classify(source, playbackContext.MediaKind);
            if (kind == TranscodeKind.DirectPlay)
            {
                continue;
            }

            var decision = _policy.Evaluate(playbackContext);
            if (_policy.IsAllowed(playbackContext, decision, kind, TranscodePolicyService.StagePlaybackInfo, applyConcurrencyLimit: true, out _))
            {
                continue;
            }

            source.TranscodingUrl = null;
            source.TranscodingContainer = null;
            source.TranscodingSubProtocol = MediaStreamProtocol.http;
            source.SupportsTranscoding = false;
            if (kind == TranscodeKind.Remux)
            {
                source.SupportsDirectStream = false;
            }

            stripped = true;
        }

        return stripped && !sources.Any(s => s.SupportsDirectPlay || s.SupportsDirectStream || !string.IsNullOrEmpty(s.TranscodingUrl));
    }

    /// <summary>
    /// Lowers the requested streaming bitrate when the matching rule defines a cap.
    /// The obsolete query parameter takes precedence over the body in Jellyfin, so setting it is sufficient.
    /// </summary>
    private void ApplyBitrateCap(ActionExecutingContext context, PlaybackRequester requester, BaseItem item)
    {
        var sources = _contextFactory.GetStaticMediaSources(item);
        var mediaSourceId = context.ActionArguments.TryGetValue("mediaSourceId", out var rawId) ? rawId as string : null;
        mediaSourceId ??= ReadDtoProperty<string>(context, "MediaSourceId");
        var source = sources.FirstOrDefault(s => string.Equals(s.Id, mediaSourceId, StringComparison.OrdinalIgnoreCase)) ?? (sources.Count > 0 ? sources[0] : null);

        var decision = _policy.Evaluate(_contextFactory.Create(requester, item, source));
        if (decision.BitrateCapBps is not int cap)
        {
            return;
        }

        int? requested = context.ActionArguments.TryGetValue("maxStreamingBitrate", out var rawBitrate) ? rawBitrate as int? : null;
        requested ??= ReadDtoProperty<int?>(context, "MaxStreamingBitrate");
        int effective = requested is int r && r > 0 ? Math.Min(r, cap) : cap;
        context.ActionArguments["maxStreamingBitrate"] = effective;

        _logger.LogDebug("Capped streaming bitrate for '{Item}' to {Bitrate} bps via {Source}", item.Name, effective, decision.Source);
    }

    // PlaybackInfoDto lives in Jellyfin.Api, which is not shipped as a NuGet package, so read it by name.
    private static T? ReadDtoProperty<T>(ActionExecutingContext context, string propertyName)
    {
        if (!context.ActionArguments.TryGetValue("playbackInfoDto", out var dto) || dto is null)
        {
            return default;
        }

        return dto.GetType().GetProperty(propertyName)?.GetValue(dto) is T value ? value : default;
    }
}
