using Jellyfin.Plugin.TranscodeControl.Configuration;
using Jellyfin.Plugin.TranscodeControl.Policy;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Session;

namespace Jellyfin.Plugin.TranscodeControl.Tests;

public class TranscodeClassifierTests
{
    private const string Url = "/videos/1/master.m3u8?MediaSourceId=1&VideoCodec=h264&AudioCodec=aac";

    [Fact]
    public void NoTranscodingUrl_IsDirectPlay()
    {
        Assert.Equal(TranscodeKind.DirectPlay, TranscodeClassifier.Classify(new MediaSourceInfo { SupportsDirectPlay = true }, MediaScope.Video));
    }

    [Theory]
    [InlineData((TranscodeReason)0, TranscodeKind.Remux)]
    [InlineData(TranscodeReason.ContainerNotSupported, TranscodeKind.Remux)]
    [InlineData(TranscodeReason.AudioCodecNotSupported, TranscodeKind.AudioTranscode)]
    [InlineData(TranscodeReason.AudioCodecNotSupported | TranscodeReason.ContainerNotSupported, TranscodeKind.AudioTranscode)]
    [InlineData(TranscodeReason.VideoCodecNotSupported, TranscodeKind.VideoTranscode)]
    [InlineData(TranscodeReason.ContainerBitrateExceedsLimit, TranscodeKind.VideoTranscode)]
    [InlineData(TranscodeReason.SubtitleCodecNotSupported, TranscodeKind.VideoTranscode)]
    [InlineData(TranscodeReason.VideoRangeTypeNotSupported | TranscodeReason.AudioChannelsNotSupported, TranscodeKind.VideoTranscode)]
    public void Reasons(TranscodeReason reasons, TranscodeKind expected)
    {
        var source = new MediaSourceInfo { TranscodingUrl = Url, TranscodeReasons = reasons };
        Assert.Equal(expected, TranscodeClassifier.Classify(source, MediaScope.Video));
    }

    [Theory]
    [InlineData("&allowVideoStreamCopy=false", TranscodeKind.VideoTranscode)]
    [InlineData("&SubtitleMethod=Encode", TranscodeKind.VideoTranscode)]
    [InlineData("&allowAudioStreamCopy=false", TranscodeKind.AudioTranscode)]
    public void UrlFlags(string suffix, TranscodeKind expected)
    {
        var source = new MediaSourceInfo { TranscodingUrl = Url + suffix };
        Assert.Equal(expected, TranscodeClassifier.Classify(source, MediaScope.Video));
    }

    [Fact]
    public void AudioItems_NeverClassifyAsVideoTranscode()
    {
        var source = new MediaSourceInfo { TranscodingUrl = "/audio/1/universal", TranscodeReasons = TranscodeReason.ContainerBitrateExceedsLimit | TranscodeReason.AudioCodecNotSupported };
        Assert.Equal(TranscodeKind.AudioTranscode, TranscodeClassifier.Classify(source, MediaScope.Audio));
    }

    [Fact]
    public void Session_WithoutTranscodingInfo_IsUnknownUnlessDirectPlay()
    {
        Assert.Equal(TranscodeKind.DirectPlay, TranscodeClassifier.Classify(PlayMethod.DirectPlay, null, MediaScope.Video));
        Assert.Null(TranscodeClassifier.Classify(PlayMethod.Transcode, null, MediaScope.Video));
        Assert.Null(TranscodeClassifier.Classify(PlayMethod.DirectStream, null, MediaScope.Video));
    }

    [Theory]
    [InlineData(false, true, TranscodeKind.VideoTranscode)]
    [InlineData(true, false, TranscodeKind.AudioTranscode)]
    [InlineData(true, true, TranscodeKind.Remux)]
    public void Session_WithTranscodingInfo(bool videoDirect, bool audioDirect, TranscodeKind expected)
    {
        var info = new TranscodingInfo { VideoCodec = "h264", AudioCodec = "aac", IsVideoDirect = videoDirect, IsAudioDirect = audioDirect };
        Assert.Equal(expected, TranscodeClassifier.Classify(PlayMethod.Transcode, info, MediaScope.Video));
    }

    [Fact]
    public void Session_AudioOnlyJob_IsNotVideoTranscode()
    {
        // Jellyfin reports IsVideoDirect = false for audio jobs because there is no output video codec.
        var info = new TranscodingInfo { VideoCodec = null!, AudioCodec = "mp3", IsVideoDirect = false, IsAudioDirect = false };
        Assert.Equal(TranscodeKind.AudioTranscode, TranscodeClassifier.Classify(PlayMethod.Transcode, info, MediaScope.Audio));
    }
}
