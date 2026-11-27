using System;
using System.Linq;
using System.Net;
using Jellyfin.Plugin.TranscodeControl.Configuration;
using Jellyfin.Plugin.TranscodeControl.Policy;

namespace Jellyfin.Plugin.TranscodeControl.Tests;

/// <summary>
/// How the winner is picked when several rules match.
/// </summary>
public class RuleSelectionTests
{
    private static readonly Guid _alice = Guid.NewGuid();

    // Alice, remote, playing a 4K HEVC file through the web client.
    private static readonly PlaybackContext _context = new()
    {
        RemoteIp = IPAddress.Parse("10.8.0.5"),
        IsLocal = false,
        UserId = _alice,
        UserName = "alice",
        Client = "Jellyfin Web",
        MediaKind = MediaScope.Video,
        SizeBytes = 40L * 1024 * 1024 * 1024,
        BitrateBps = 60_000_000,
        VideoHeight = 2160,
        VideoCodec = "hevc",
    };

    private static TranscodeRule Rule(string name, TranscodeAction action, Action<TranscodeRule>? configure = null)
    {
        var rule = new TranscodeRule { Name = name, Action = action };
        configure?.Invoke(rule);
        return rule;
    }

    private static PolicyDecision Evaluate(RuleResolution resolution, params TranscodeRule[] rules)
        => RuleEvaluator.Evaluate(new PluginConfiguration { RuleResolution = resolution, Rules = rules }, _context);

    [Fact]
    public void MostSpecific_BroadRuleListedFirstDoesNotShadowNarrowRule()
    {
        var broad = Rule("Remote blocked", TranscodeAction.BlockAllTranscode, r => r.Network = NetworkScope.Remote);
        var narrow = Rule("Alice remote allowed", TranscodeAction.AllowAll, r => { r.Network = NetworkScope.Remote; r.UserIds = [_alice]; });

        Assert.Equal("Remote blocked", Evaluate(RuleResolution.FirstMatch, broad, narrow).MatchedRule?.Name);
        Assert.Equal("Alice remote allowed", Evaluate(RuleResolution.MostSpecific, broad, narrow).MatchedRule?.Name);
    }

    [Fact]
    public void MostSpecific_WhoBeatsWhereBeatsWhat()
    {
        var what = Rule("4K hevc big files", TranscodeAction.DirectPlayOnly, r => { r.MinVideoHeight = 2160; r.VideoCodecs = "hevc"; r.MinFileSizeMb = 1000; r.MediaType = MediaScope.Video; });
        var where = Rule("VPN", TranscodeAction.BlockAllTranscode, r => r.IpRanges = "10.8.0.0/24");
        var who = Rule("Web client", TranscodeAction.AllowAll, r => r.Clients = "web");

        Assert.Equal("Web client", Evaluate(RuleResolution.MostSpecific, what, where, who).MatchedRule?.Name);
        Assert.Equal("VPN", Evaluate(RuleResolution.MostSpecific, what, where).MatchedRule?.Name);
    }

    [Fact]
    public void MostSpecific_MoreConditionsInSameCategoryWin()
    {
        var one = Rule("4K", TranscodeAction.BlockVideoTranscode, r => r.MinVideoHeight = 2160);
        var two = Rule("4K hevc", TranscodeAction.AllowAll, r => { r.MinVideoHeight = 2160; r.VideoCodecs = "hevc"; });

        Assert.Equal("4K hevc", Evaluate(RuleResolution.MostSpecific, one, two).MatchedRule?.Name);
    }

    [Fact]
    public void Specificity_IsComputedPerCategory()
    {
        var rule = Rule("x", TranscodeAction.AllowAll, r =>
        {
            r.UserIds = [_alice];
            r.Clients = "web";
            r.IpRanges = "10.0.0.0/8";
            r.InvertIpRanges = true;
            r.Network = NetworkScope.Remote;
            r.MinVideoHeight = 1;
            r.MaxVideoHeight = 4000;
            r.LibraryIds = [Guid.NewGuid()];
        });

        Assert.Equal(new RuleSpecificity(3, 2, 2), RuleSpecificity.Of(rule));
        Assert.Equal("3·2·2", RuleSpecificity.Of(rule).ToString());
        Assert.True(new RuleSpecificity(1, 0, 0) > new RuleSpecificity(0, 3, 6));
    }

    [Fact]
    public void Ties_AreBrokenByListOrder()
    {
        var first = Rule("first", TranscodeAction.AllowAll, r => r.Network = NetworkScope.Remote);
        var second = Rule("second", TranscodeAction.AllowAll, r => r.Network = NetworkScope.Remote);

        foreach (var mode in Enum.GetValues<RuleResolution>())
        {
            Assert.Equal("first", Evaluate(mode, first, second).MatchedRule?.Name);
            Assert.Equal("second", Evaluate(mode, second, first).MatchedRule?.Name);
        }
    }

    [Fact]
    public void MostRestrictive_StrictestActionWinsRegardlessOfOrder()
    {
        var allow = Rule("allow", TranscodeAction.AllowAll);
        var noVideo = Rule("no video", TranscodeAction.BlockVideoTranscode);
        var noTranscode = Rule("no transcode", TranscodeAction.BlockAllTranscode);

        var decision = Evaluate(RuleResolution.MostRestrictive, allow, noTranscode, noVideo);

        Assert.Equal("no transcode", decision.MatchedRule?.Name);
        Assert.Equal(TranscodeAction.BlockAllTranscode, decision.Action);
    }

    [Fact]
    public void MostPermissive_MostLenientActionWins()
    {
        var noTranscode = Rule("no transcode", TranscodeAction.BlockAllTranscode);
        var noVideo = Rule("no video", TranscodeAction.BlockVideoTranscode);

        Assert.Equal("no video", Evaluate(RuleResolution.MostPermissive, noTranscode, noVideo).MatchedRule?.Name);
    }

    [Theory]
    [InlineData(RuleResolution.MostSpecific)]
    [InlineData(RuleResolution.MostRestrictive)]
    [InlineData(RuleResolution.MostPermissive)]
    [InlineData(RuleResolution.FirstMatch)]
    public void Priority_BeatsEveryStrategy(RuleResolution mode)
    {
        // The specific, strict, first-listed rule loses to a broad rule with a higher priority.
        var strictSpecific = Rule("strict", TranscodeAction.DirectPlayOnly, r => { r.UserIds = [_alice]; r.IpRanges = "10.8.0.0/24"; });
        var adminOverride = Rule("override", TranscodeAction.BlockVideoTranscode, r => r.Priority = 10);
        var lenientLow = Rule("lenient", TranscodeAction.AllowAll);

        var decision = Evaluate(mode, strictSpecific, lenientLow, adminOverride);

        Assert.Equal("override", decision.MatchedRule?.Name);
        Assert.Contains("highest priority (10)", decision.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Priority_OnlyAppliesToMatchingRules()
    {
        var highButNotMatching = Rule("local admin", TranscodeAction.AllowAll, r => { r.Priority = 100; r.Network = NetworkScope.Local; });
        var normal = Rule("remote", TranscodeAction.BlockAllTranscode, r => r.Network = NetworkScope.Remote);

        Assert.Equal("remote", Evaluate(RuleResolution.MostSpecific, highButNotMatching, normal).MatchedRule?.Name);
    }

    [Fact]
    public void BitrateCaps_CombineWithinWinningTier()
    {
        var vpnCap = Rule("VPN cap", TranscodeAction.AllowAll, r => { r.IpRanges = "10.8.0.0/24"; r.MaxStreamingBitrateMbps = 8; });
        var userCap = Rule("Alice", TranscodeAction.AllowAll, r => { r.UserIds = [_alice]; r.MaxStreamingBitrateMbps = 20; });
        var config = new PluginConfiguration { Rules = [vpnCap, userCap] };

        var combined = RuleEvaluator.Evaluate(config, _context);
        Assert.Equal("Alice", combined.MatchedRule?.Name);
        Assert.Equal(8_000_000, combined.BitrateCapBps);

        config.CombineBitrateCaps = false;
        Assert.Equal(20_000_000, RuleEvaluator.Evaluate(config, _context).BitrateCapBps);
    }

    [Fact]
    public void BitrateCaps_FromLowerPriorityTiersAreIgnored()
    {
        var vpnCap = Rule("VPN cap", TranscodeAction.AllowAll, r => { r.IpRanges = "10.8.0.0/24"; r.MaxStreamingBitrateMbps = 8; });
        var admin = Rule("Admin", TranscodeAction.AllowAll, r => { r.UserIds = [_alice]; r.Priority = 1; });

        Assert.Null(RuleEvaluator.Evaluate(new PluginConfiguration { Rules = [vpnCap, admin] }, _context).BitrateCapBps);
    }

    [Fact]
    public void Candidates_ExplainEveryRule()
    {
        var disabled = Rule("disabled", TranscodeAction.AllowAll, r => r.Enabled = false);
        var local = Rule("local", TranscodeAction.AllowAll, r => r.Network = NetworkScope.Local);
        var bigFiles = Rule("big", TranscodeAction.AllowAll, r => r.MinFileSizeMb = 100_000);
        var bob = Rule("bob", TranscodeAction.AllowAll, r => r.UserIds = [Guid.NewGuid()]);
        var winner = Rule("remote", TranscodeAction.BlockAllTranscode, r => r.Network = NetworkScope.Remote);

        var decision = Evaluate(RuleResolution.MostSpecific, disabled, local, bigFiles, bob, winner);
        var byName = decision.Candidates.ToDictionary(c => c.Rule.Name);

        Assert.Equal(5, decision.Candidates.Count);
        Assert.Equal("rule is disabled", byName["disabled"].FailedCondition);
        Assert.Equal("client is not on the local network", byName["local"].FailedCondition);
        Assert.Equal("file size 40960 MB is below 100000 MB", byName["big"].FailedCondition);
        Assert.Equal("user alice is not selected", byName["bob"].FailedCondition);
        Assert.True(byName["remote"].Matched);
        Assert.Equal(4, byName["remote"].Position);
        Assert.Equal("'remote' is the only matching rule.", decision.Explanation);
    }

    [Fact]
    public void Explanation_DescribesStrategyAndTieBreak()
    {
        var a = Rule("a", TranscodeAction.AllowAll, r => r.Network = NetworkScope.Remote);
        var b = Rule("b", TranscodeAction.AllowAll, r => r.Network = NetworkScope.Remote);
        var c = Rule("c", TranscodeAction.AllowAll);

        var decision = Evaluate(RuleResolution.MostSpecific, a, b, c);

        Assert.Equal("'a' wins: it is the most specific (0·1·0); it comes first in the list among equals.", decision.Explanation);
    }

    [Fact]
    public void NoMatch_UsesDefaultActionAndSaysSo()
    {
        var config = new PluginConfiguration
        {
            DefaultAction = TranscodeAction.BlockVideoTranscode,
            Rules = [Rule("local", TranscodeAction.AllowAll, r => r.Network = NetworkScope.Local)],
        };

        var decision = RuleEvaluator.Evaluate(config, _context);

        Assert.Null(decision.MatchedRule);
        Assert.Equal(TranscodeAction.BlockVideoTranscode, decision.Action);
        Assert.Single(decision.Candidates);
        Assert.Contains("default action", decision.Explanation, StringComparison.Ordinal);
    }
}
