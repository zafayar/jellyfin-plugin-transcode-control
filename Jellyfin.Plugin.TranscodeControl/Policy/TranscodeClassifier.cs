using System;
using Jellyfin.Plugin.TranscodeControl.Configuration;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Session;

namespace Jellyfin.Plugin.TranscodeControl.Policy;

/// <summary>
/// Works out how much work the server would do (or is doing) for a stream.
/// </summary>
public static class TranscodeClassifier
{
    /// <summary>
    /// Reasons that force the video stream to be re-encoded. Subtitle burn-in also re-encodes video.
    /// </summary>
    public const TranscodeReason VideoReasons =
        TranscodeReason.VideoCodecNotSupported
        | TranscodeReason.VideoProfileNotSupported
        | TranscodeReason.VideoRangeTypeNotSupported
        | TranscodeReason.VideoCodecTagNotSupported
        | TranscodeReason.VideoLevelNotSupported
        | TranscodeReason.VideoResolutionNotSupported
        | TranscodeReason.VideoBitDepthNotSupported
        | TranscodeReason.VideoFramerateNotSupported
        | TranscodeReason.VideoRotationNotSupported
        | TranscodeReason.RefFramesNotSupported
        | TranscodeReason.AnamorphicVideoNotSupported
        | TranscodeReason.InterlacedVideoNotSupported
        | TranscodeReason.VideoBitrateNotSupported
        | TranscodeReason.ContainerBitrateExceedsLimit
        | TranscodeReason.UnknownVideoStreamInfo
        | TranscodeReason.SubtitleCodecNotSupported;

    /// <summary>
    /// Reasons that force the audio stream to be re-encoded.
    /// </summary>
    public const TranscodeReason AudioReasons =
        TranscodeReason.AudioCodecNotSupported
        | TranscodeReason.SecondaryAudioNotSupported
        | TranscodeReason.AudioChannelsNotSupported
        | TranscodeReason.AudioProfileNotSupported
        | TranscodeReason.AudioSampleRateNotSupported
        | TranscodeReason.AudioBitDepthNotSupported
        | TranscodeReason.AudioBitrateNotSupported
        | TranscodeReason.UnknownAudioStreamInfo;

    /// <summary>
    /// Classifies a media source as returned by the PlaybackInfo endpoint after the server chose a delivery method.
    /// </summary>
    /// <param name="source">The media source.</param>
    /// <param name="mediaKind">The kind of media.</param>
    /// <returns>The classification.</returns>
    public static TranscodeKind Classify(MediaSourceInfo source, MediaScope mediaKind)
    {
        ArgumentNullException.ThrowIfNull(source);

        var url = source.TranscodingUrl;
        if (string.IsNullOrEmpty(url))
        {
            // No server-side processing offered: the client plays (or progressively streams) the original file.
            return TranscodeKind.DirectPlay;
        }

        var reasons = source.TranscodeReasons;
        bool videoForced = Has(url, "allowVideoStreamCopy=false") || Has(url, "SubtitleMethod=Encode") || Has(url, "alwaysBurnInSubtitleWhenTranscoding=true");
        bool audioForced = Has(url, "allowAudioStreamCopy=false");

        if (mediaKind != MediaScope.Audio && (videoForced || (reasons & VideoReasons) != 0))
        {
            return TranscodeKind.VideoTranscode;
        }

        if (audioForced || (reasons & AudioReasons) != 0)
        {
            return TranscodeKind.AudioTranscode;
        }

        // Only container-level reasons (or none): streams are copied into a new container.
        return TranscodeKind.Remux;
    }

    /// <summary>
    /// Classifies a running session. Returns <c>null</c> while the server has not reported transcoding details yet.
    /// </summary>
    /// <param name="playMethod">The play method reported by the client.</param>
    /// <param name="info">The transcoding info reported by the server, if any.</param>
    /// <param name="mediaKind">The kind of media.</param>
    /// <returns>The classification, or <c>null</c> if unknown.</returns>
    public static TranscodeKind? Classify(PlayMethod? playMethod, TranscodingInfo? info, MediaScope mediaKind)
    {
        if (playMethod == PlayMethod.DirectPlay && info is null)
        {
            return TranscodeKind.DirectPlay;
        }

        if (info is null)
        {
            // No transcoding job reported (yet). A DirectStream without a job is a static file stream,
            // a Transcode without one has not started; either way there is nothing to judge.
            return null;
        }

        // Audio-only jobs have no output video codec, which Jellyfin reports as IsVideoDirect = false.
        bool hasVideo = mediaKind != MediaScope.Audio && !string.IsNullOrEmpty(info.VideoCodec);
        if (hasVideo && !info.IsVideoDirect)
        {
            return TranscodeKind.VideoTranscode;
        }

        if (!info.IsAudioDirect && !string.IsNullOrEmpty(info.AudioCodec))
        {
            return TranscodeKind.AudioTranscode;
        }

        return TranscodeKind.Remux;
    }

    private static bool Has(string url, string fragment) => url.Contains(fragment, StringComparison.OrdinalIgnoreCase);
}
