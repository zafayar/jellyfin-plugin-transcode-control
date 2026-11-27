using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Plugin.TranscodeControl.Configuration;

namespace Jellyfin.Plugin.TranscodeControl.Policy;

/// <summary>
/// Pure rule engine: maps a <see cref="PlaybackContext"/> to a <see cref="PolicyDecision"/>.
/// <para>
/// Selection happens in three steps:
/// 1. every enabled rule whose conditions all hold is a candidate;
/// 2. only candidates with the highest <see cref="TranscodeRule.Priority"/> are kept;
/// 3. the <see cref="RuleResolution"/> strategy picks among them, and list order breaks any remaining tie.
/// </para>
/// </summary>
public static class RuleEvaluator
{
    private const double BytesPerMegabyte = 1024d * 1024d;
    private const double BitsPerMegabit = 1_000_000d;
    private static readonly char[] _listSeparators = [',', ';', '\n', '\r'];

    /// <summary>
    /// Selects the rule that applies to <paramref name="context"/>.
    /// </summary>
    /// <param name="configuration">The plugin configuration.</param>
    /// <param name="context">The playback context.</param>
    /// <returns>The decision, including an explanation and the fate of every rule.</returns>
    public static PolicyDecision Evaluate(PluginConfiguration configuration, PlaybackContext context)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(context);

        var rules = configuration.Rules ?? [];
        var candidates = new List<RuleCandidate>(rules.Length);
        for (int i = 0; i < rules.Length; i++)
        {
            var rule = rules[i];
            if (rule is null)
            {
                continue;
            }

            string? failed = rule.Enabled ? GetFailedCondition(rule, context) : "rule is disabled";
            candidates.Add(new RuleCandidate(rule, i, failed is null, failed, RuleSpecificity.Of(rule)));
        }

        var matched = candidates.Where(c => c.Matched).ToList();
        if (matched.Count == 0)
        {
            return new PolicyDecision(null, configuration.DefaultAction, null)
            {
                Explanation = "No rule matched; the default action applies.",
                Candidates = candidates,
            };
        }

        int topPriority = matched.Max(c => c.Rule.Priority);
        var tier = matched.Where(c => c.Rule.Priority == topPriority).ToList();
        var winner = SelectWinner(tier, configuration.RuleResolution);

        int? cap = configuration.CombineBitrateCaps
            ? tier.Select(c => ToBps(c.Rule.MaxStreamingBitrateMbps)).Where(c => c is not null).Min()
            : ToBps(winner.Rule.MaxStreamingBitrateMbps);

        return new PolicyDecision(winner.Rule, winner.Rule.Action, cap)
        {
            Explanation = Explain(winner, matched, tier, configuration.RuleResolution, cap, configuration.CombineBitrateCaps),
            Candidates = candidates,
        };
    }

    /// <summary>
    /// Decides whether a stream of the given <paramref name="kind"/> may be delivered.
    /// </summary>
    /// <param name="decision">The policy decision for the playback.</param>
    /// <param name="kind">What the server would have to do.</param>
    /// <param name="activeVideoTranscodes">Number of video transcodes currently running for other devices.</param>
    /// <param name="maxConcurrentVideoTranscodes">The global limit (0 = unlimited).</param>
    /// <param name="reason">Why the stream was denied, when it was.</param>
    /// <returns><c>true</c> when allowed.</returns>
    public static bool IsAllowed(PolicyDecision decision, TranscodeKind kind, int activeVideoTranscodes, int maxConcurrentVideoTranscodes, out string reason)
    {
        ArgumentNullException.ThrowIfNull(decision);

        if (kind > decision.MaxAllowedKind)
        {
            reason = $"{kind} is not permitted by {decision.Source} ({decision.Action})";
            return false;
        }

        if (kind == TranscodeKind.VideoTranscode && maxConcurrentVideoTranscodes > 0 && activeVideoTranscodes >= maxConcurrentVideoTranscodes)
        {
            reason = $"concurrent video transcode limit reached ({activeVideoTranscodes}/{maxConcurrentVideoTranscodes})";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>
    /// Returns <c>true</c> when every condition configured on <paramref name="rule"/> holds for <paramref name="context"/>.
    /// </summary>
    /// <param name="rule">The rule.</param>
    /// <param name="context">The playback context.</param>
    /// <returns>Whether the rule matches.</returns>
    public static bool Matches(TranscodeRule rule, PlaybackContext context) => GetFailedCondition(rule, context) is null;

    /// <summary>
    /// Returns a description of the first condition of <paramref name="rule"/> that does not hold,
    /// or <c>null</c> when all of them do.
    /// </summary>
    /// <param name="rule">The rule.</param>
    /// <param name="context">The playback context.</param>
    /// <returns>The failed condition, or <c>null</c>.</returns>
    public static string? GetFailedCondition(TranscodeRule rule, PlaybackContext context)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(context);

        if (rule.Network == NetworkScope.Local && !context.IsLocal)
        {
            return "client is not on the local network";
        }

        if (rule.Network == NetworkScope.Remote && context.IsLocal)
        {
            return "client is on the local network";
        }

        if (!string.IsNullOrWhiteSpace(rule.IpRanges))
        {
            if (context.RemoteIp is null)
            {
                return "client IP is unknown";
            }

            bool inRange = IpRangeMatcher.Contains(rule.IpRanges, context.RemoteIp);
            if (inRange == rule.InvertIpRanges)
            {
                return rule.InvertIpRanges
                    ? $"client IP {context.RemoteIp} is in the excluded ranges"
                    : $"client IP {context.RemoteIp} is not in the listed ranges";
            }
        }

        if (!MatchesList(rule.Clients, value => Contains(context.Client, value) || Contains(context.DeviceName, value)))
        {
            return $"client '{context.Client ?? context.DeviceName ?? "unknown"}' is not listed";
        }

        if (rule.UserIds is { Length: > 0 } && !rule.UserIds.Contains(context.UserId))
        {
            return $"user {context.UserName ?? "(none)"} is not selected";
        }

        if (rule.MediaType != MediaScope.Any && rule.MediaType != context.MediaKind)
        {
            return $"media is {(context.MediaKind == MediaScope.Any ? "of unknown type" : context.MediaKind.ToString())}, not {rule.MediaType}";
        }

        if (rule.LibraryIds is { Length: > 0 } && !rule.LibraryIds.Any(context.LibraryIds.Contains))
        {
            return "item is not in a selected library";
        }

        if (!MatchesList(rule.VideoCodecs, value => string.Equals(value, context.VideoCodec, StringComparison.OrdinalIgnoreCase)))
        {
            return $"video codec {context.VideoCodec ?? "unknown"} is not listed";
        }

        return RangeFailure("file size", context.SizeBytes / BytesPerMegabyte, rule.MinFileSizeMb, rule.MaxFileSizeMb, "MB")
            ?? RangeFailure("source bitrate", context.BitrateBps / BitsPerMegabit, rule.MinSourceBitrateMbps, rule.MaxSourceBitrateMbps, "Mbps")
            ?? RangeFailure("video height", context.VideoHeight, rule.MinVideoHeight, rule.MaxVideoHeight, "px");
    }

    private static RuleCandidate SelectWinner(List<RuleCandidate> tier, RuleResolution resolution)
    {
        // OrderBy is stable, so list position breaks every remaining tie.
        IEnumerable<RuleCandidate> ordered = resolution switch
        {
            RuleResolution.MostSpecific => tier.OrderByDescending(c => c.Specificity),
            RuleResolution.MostRestrictive => tier.OrderByDescending(c => c.Rule.Action),
            RuleResolution.MostPermissive => tier.OrderBy(c => c.Rule.Action),
            _ => tier,
        };

        return ordered.ThenByPosition().First();
    }

    private static IOrderedEnumerable<RuleCandidate> ThenByPosition(this IEnumerable<RuleCandidate> source)
        => source is IOrderedEnumerable<RuleCandidate> ordered ? ordered.ThenBy(c => c.Position) : source.OrderBy(c => c.Position);

    private static string Explain(RuleCandidate winner, List<RuleCandidate> matched, List<RuleCandidate> tier, RuleResolution resolution, int? cap, bool combineCaps)
    {
        var name = $"'{winner.Rule.Name}'";
        string text;
        if (matched.Count == 1)
        {
            text = $"{name} is the only matching rule.";
        }
        else
        {
            var parts = new List<string>();
            if (tier.Count < matched.Count)
            {
                parts.Add($"it has the highest priority ({winner.Rule.Priority}) of {matched.Count} matching rules");
            }

            if (tier.Count > 1)
            {
                var others = tier.Where(c => c != winner).ToList();
                bool tieOnStrategy = resolution switch
                {
                    RuleResolution.MostSpecific => others.Any(c => c.Specificity == winner.Specificity),
                    RuleResolution.MostRestrictive or RuleResolution.MostPermissive => others.Any(c => c.Rule.Action == winner.Rule.Action),
                    _ => true,
                };

                parts.Add(resolution switch
                {
                    RuleResolution.MostSpecific => $"it is the most specific ({winner.Specificity})",
                    RuleResolution.MostRestrictive => $"its action ({winner.Rule.Action}) is the strictest",
                    RuleResolution.MostPermissive => $"its action ({winner.Rule.Action}) is the most lenient",
                    _ => "it comes first in the list",
                });

                if (tieOnStrategy && resolution != RuleResolution.FirstMatch)
                {
                    parts.Add("it comes first in the list among equals");
                }
            }

            text = $"{name} wins: {string.Join("; ", parts)}.";
        }

        if (cap is int bps)
        {
            var mbps = (bps / BitsPerMegabit).ToString("0.##", CultureInfo.InvariantCulture);
            text += combineCaps && tier.Count(c => c.Rule.MaxStreamingBitrateMbps > 0) > 1
                ? $" Bitrate capped at {mbps} Mbps (lowest cap of the matching rules)."
                : $" Bitrate capped at {mbps} Mbps.";
        }

        return text;
    }

    // An unset bound is ignored; if any bound is set but the value is unknown the condition fails,
    // so a "files larger than 20 GB" rule never fires for items whose size Jellyfin does not know.
    private static string? RangeFailure(string what, double? value, double? min, double? max, string unit)
    {
        if (min is null && max is null)
        {
            return null;
        }

        if (value is null)
        {
            return $"{what} is unknown";
        }

        var shown = value.Value.ToString("0.##", CultureInfo.InvariantCulture);
        if (min is not null && value < min)
        {
            return $"{what} {shown} {unit} is below {min.Value.ToString(CultureInfo.InvariantCulture)} {unit}";
        }

        if (max is not null && value > max)
        {
            return $"{what} {shown} {unit} is above {max.Value.ToString(CultureInfo.InvariantCulture)} {unit}";
        }

        return null;
    }

    private static string? RangeFailure(string what, int? value, int? min, int? max, string unit)
        => RangeFailure(what, (double?)value, min, max, unit);

    private static bool MatchesList(string? list, Func<string, bool> predicate)
    {
        if (string.IsNullOrWhiteSpace(list))
        {
            return true;
        }

        return list.Split(_listSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(predicate);
    }

    private static bool Contains(string? haystack, string needle)
        => haystack is not null && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static int? ToBps(double? mbps)
    {
        if (mbps is not > 0)
        {
            return null;
        }

        return (int)Math.Min(int.MaxValue, mbps.Value * BitsPerMegabit);
    }
}
