using System;
using System.Net;
using Jellyfin.Plugin.TranscodeControl.Configuration;
using Jellyfin.Plugin.TranscodeControl.Policy;

namespace Jellyfin.Plugin.TranscodeControl.Tests;

public class RuleEvaluatorTests
{
    private const long OneGb = 1024L * 1024 * 1024;

    private static PlaybackContext Remote4kHevc(long size = 40 * OneGb) => new()
    {
        RemoteIp = IPAddress.Parse("203.0.113.7"),
        IsLocal = false,
        UserId = Guid.NewGuid(),
        Client = "Jellyfin Web",
        DeviceName = "Firefox",
        MediaKind = MediaScope.Video,
        SizeBytes = size,
        BitrateBps = 60_000_000,
        VideoHeight = 2160,
        VideoCodec = "hevc",
    };

    private static PluginConfiguration Config(params TranscodeRule[] rules) => new() { Rules = rules };

    [Fact]
    public void NoRules_UsesDefaultAction()
    {
        var decision = RuleEvaluator.Evaluate(new PluginConfiguration { DefaultAction = TranscodeAction.BlockVideoTranscode }, Remote4kHevc());

        Assert.Null(decision.MatchedRule);
        Assert.Equal(TranscodeAction.BlockVideoTranscode, decision.Action);
    }

    [Fact]
    public void EmptyRule_MatchesEverything()
    {
        var rule = new TranscodeRule { Action = TranscodeAction.DirectPlayOnly };
        Assert.Same(rule, RuleEvaluator.Evaluate(Config(rule), Remote4kHevc()).MatchedRule);
    }

    [Fact]
    public void FirstMatchingRuleWins_AndDisabledRulesAreSkipped()
    {
        var disabled = new TranscodeRule { Name = "off", Enabled = false };
        var local = new TranscodeRule { Name = "local", Network = NetworkScope.Local, Action = TranscodeAction.AllowAll };
        var remote = new TranscodeRule { Name = "remote", Network = NetworkScope.Remote, Action = TranscodeAction.BlockAllTranscode };
        var fallback = new TranscodeRule { Name = "fallback", Action = TranscodeAction.AllowAll };

        var config = Config(disabled, local, remote, fallback);
        config.RuleResolution = RuleResolution.FirstMatch;
        var decision = RuleEvaluator.Evaluate(config, Remote4kHevc());

        Assert.Equal("remote", decision.MatchedRule?.Name);
        Assert.Equal(TranscodeKind.Remux, decision.MaxAllowedKind);
    }

    [Theory]
    [InlineData(NetworkScope.Any, true, true)]
    [InlineData(NetworkScope.Any, false, true)]
    [InlineData(NetworkScope.Local, true, true)]
    [InlineData(NetworkScope.Local, false, false)]
    [InlineData(NetworkScope.Remote, true, false)]
    [InlineData(NetworkScope.Remote, false, true)]
    public void Network(NetworkScope scope, bool isLocal, bool expected)
    {
        var rule = new TranscodeRule { Network = scope };
        Assert.Equal(expected, RuleEvaluator.Matches(rule, Remote4kHevc() with { IsLocal = isLocal }));
    }

    [Theory]
    [InlineData("203.0.113.0/24", false, true)]
    [InlineData("203.0.113.7", false, true)]
    [InlineData("10.0.0.0/8, 192.168.0.0/16", false, false)]
    [InlineData("10.0.0.0/8, 192.168.0.0/16", true, true)]
    [InlineData("203.0.113.0/24", true, false)]
    public void IpRanges(string ranges, bool invert, bool expected)
    {
        var rule = new TranscodeRule { IpRanges = ranges, InvertIpRanges = invert };
        Assert.Equal(expected, RuleEvaluator.Matches(rule, Remote4kHevc()));
    }

    [Fact]
    public void IpRanges_MatchIpv4MappedIpv6Clients()
    {
        var rule = new TranscodeRule { IpRanges = "192.168.1.0/24" };
        var context = Remote4kHevc() with { RemoteIp = IPAddress.Parse("::ffff:192.168.1.50") };
        Assert.True(RuleEvaluator.Matches(rule, context));
    }

    [Fact]
    public void IpRanges_WithUnknownIp_DoNotMatch()
    {
        var rule = new TranscodeRule { IpRanges = "0.0.0.0/0" };
        Assert.False(RuleEvaluator.Matches(rule, Remote4kHevc() with { RemoteIp = null }));
    }

    [Theory]
    [InlineData(20_000d, null, true)]
    [InlineData(50_000d, null, false)]
    [InlineData(null, 50_000d, true)]
    [InlineData(null, 20_000d, false)]
    [InlineData(40_960d, 40_960d, true)]
    public void FileSize(double? minMb, double? maxMb, bool expected)
    {
        var rule = new TranscodeRule { MinFileSizeMb = minMb, MaxFileSizeMb = maxMb };
        Assert.Equal(expected, RuleEvaluator.Matches(rule, Remote4kHevc()));
    }

    [Fact]
    public void FileSize_UnknownSize_DoesNotMatch()
    {
        var rule = new TranscodeRule { MinFileSizeMb = 1 };
        Assert.False(RuleEvaluator.Matches(rule, Remote4kHevc() with { SizeBytes = null }));
    }

    [Theory]
    [InlineData(40d, null, true)]
    [InlineData(80d, null, false)]
    [InlineData(null, 59.9d, false)]
    public void SourceBitrate(double? min, double? max, bool expected)
    {
        var rule = new TranscodeRule { MinSourceBitrateMbps = min, MaxSourceBitrateMbps = max };
        Assert.Equal(expected, RuleEvaluator.Matches(rule, Remote4kHevc()));
    }

    [Theory]
    [InlineData(2160, null, true)]
    [InlineData(null, 1080, false)]
    public void VideoHeight(int? min, int? max, bool expected)
    {
        var rule = new TranscodeRule { MinVideoHeight = min, MaxVideoHeight = max };
        Assert.Equal(expected, RuleEvaluator.Matches(rule, Remote4kHevc()));
    }

    [Theory]
    [InlineData("hevc", true)]
    [InlineData("h264, HEVC", true)]
    [InlineData("av1,h264", false)]
    public void VideoCodecs(string codecs, bool expected)
    {
        var rule = new TranscodeRule { VideoCodecs = codecs };
        Assert.Equal(expected, RuleEvaluator.Matches(rule, Remote4kHevc()));
    }

    [Theory]
    [InlineData("web", true)]
    [InlineData("firefox", true)]
    [InlineData("Roku, Infuse", false)]
    public void Clients_MatchClientOrDeviceSubstring(string clients, bool expected)
    {
        var rule = new TranscodeRule { Clients = clients };
        Assert.Equal(expected, RuleEvaluator.Matches(rule, Remote4kHevc()));
    }

    [Fact]
    public void Users_AndLibraries()
    {
        var library = Guid.NewGuid();
        var context = Remote4kHevc() with { LibraryIds = [library] };

        Assert.True(RuleEvaluator.Matches(new TranscodeRule { UserIds = [context.UserId] }, context));
        Assert.False(RuleEvaluator.Matches(new TranscodeRule { UserIds = [Guid.NewGuid()] }, context));
        Assert.True(RuleEvaluator.Matches(new TranscodeRule { LibraryIds = [Guid.NewGuid(), library] }, context));
        Assert.False(RuleEvaluator.Matches(new TranscodeRule { LibraryIds = [Guid.NewGuid()] }, context));
    }

    [Theory]
    [InlineData(MediaScope.Any, true)]
    [InlineData(MediaScope.Video, true)]
    [InlineData(MediaScope.Audio, false)]
    public void MediaType(MediaScope scope, bool expected)
    {
        Assert.Equal(expected, RuleEvaluator.Matches(new TranscodeRule { MediaType = scope }, Remote4kHevc()));
    }

    [Fact]
    public void AllConditionsMustMatch()
    {
        var rule = new TranscodeRule { Network = NetworkScope.Remote, MinVideoHeight = 2160, VideoCodecs = "av1" };
        Assert.False(RuleEvaluator.Matches(rule, Remote4kHevc()));
    }

    [Theory]
    [InlineData(TranscodeAction.AllowAll, TranscodeKind.VideoTranscode, true)]
    [InlineData(TranscodeAction.BlockVideoTranscode, TranscodeKind.VideoTranscode, false)]
    [InlineData(TranscodeAction.BlockVideoTranscode, TranscodeKind.AudioTranscode, true)]
    [InlineData(TranscodeAction.BlockAllTranscode, TranscodeKind.AudioTranscode, false)]
    [InlineData(TranscodeAction.BlockAllTranscode, TranscodeKind.Remux, true)]
    [InlineData(TranscodeAction.DirectPlayOnly, TranscodeKind.Remux, false)]
    [InlineData(TranscodeAction.DirectPlayOnly, TranscodeKind.DirectPlay, true)]
    public void IsAllowed_ByAction(TranscodeAction action, TranscodeKind kind, bool expected)
    {
        var decision = new PolicyDecision(null, action, null);
        Assert.Equal(expected, RuleEvaluator.IsAllowed(decision, kind, 0, 0, out _));
    }

    [Fact]
    public void IsAllowed_ConcurrencyLimitOnlyAffectsVideoTranscodes()
    {
        var decision = new PolicyDecision(null, TranscodeAction.AllowAll, null);

        Assert.False(RuleEvaluator.IsAllowed(decision, TranscodeKind.VideoTranscode, 2, 2, out var reason));
        Assert.Contains("limit", reason, StringComparison.Ordinal);
        Assert.True(RuleEvaluator.IsAllowed(decision, TranscodeKind.VideoTranscode, 1, 2, out _));
        Assert.True(RuleEvaluator.IsAllowed(decision, TranscodeKind.AudioTranscode, 5, 2, out _));
        Assert.True(RuleEvaluator.IsAllowed(decision, TranscodeKind.VideoTranscode, 9, 0, out _));
    }

    [Fact]
    public void BitrateCap_IsConvertedToBps()
    {
        var rule = new TranscodeRule { Action = TranscodeAction.AllowAll, MaxStreamingBitrateMbps = 8.5 };
        Assert.Equal(8_500_000, RuleEvaluator.Evaluate(Config(rule), Remote4kHevc()).BitrateCapBps);
    }
}
