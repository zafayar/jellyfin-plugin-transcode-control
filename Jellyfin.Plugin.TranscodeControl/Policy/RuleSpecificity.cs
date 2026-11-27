using System;
using Jellyfin.Plugin.TranscodeControl.Configuration;

namespace Jellyfin.Plugin.TranscodeControl.Policy;

/// <summary>
/// How narrowly a rule targets playback, compared category by category like CSS selector specificity:
/// <see cref="Who"/> first, then <see cref="Where"/>, then <see cref="What"/>. A rule naming users always
/// beats a rule that only names a network, regardless of how many media conditions the latter has.
/// </summary>
/// <param name="Who">Users (2) and client names (1).</param>
/// <param name="Where">IP ranges (2, or 1 when inverted) and network scope (1).</param>
/// <param name="What">One point per media condition: media type, libraries, codecs, size, bitrate, height.</param>
public readonly record struct RuleSpecificity(int Who, int Where, int What) : IComparable<RuleSpecificity>
{
    /// <summary>Greater-than operator.</summary>
    /// <param name="left">Left.</param>
    /// <param name="right">Right.</param>
    /// <returns>Result.</returns>
    public static bool operator >(RuleSpecificity left, RuleSpecificity right) => left.CompareTo(right) > 0;

    /// <summary>Less-than operator.</summary>
    /// <param name="left">Left.</param>
    /// <param name="right">Right.</param>
    /// <returns>Result.</returns>
    public static bool operator <(RuleSpecificity left, RuleSpecificity right) => left.CompareTo(right) < 0;

    /// <summary>Greater-or-equal operator.</summary>
    /// <param name="left">Left.</param>
    /// <param name="right">Right.</param>
    /// <returns>Result.</returns>
    public static bool operator >=(RuleSpecificity left, RuleSpecificity right) => left.CompareTo(right) >= 0;

    /// <summary>Less-or-equal operator.</summary>
    /// <param name="left">Left.</param>
    /// <param name="right">Right.</param>
    /// <returns>Result.</returns>
    public static bool operator <=(RuleSpecificity left, RuleSpecificity right) => left.CompareTo(right) <= 0;

    /// <summary>
    /// Computes the specificity of a rule.
    /// </summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The specificity.</returns>
    public static RuleSpecificity Of(TranscodeRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        int who = (rule.UserIds is { Length: > 0 } ? 2 : 0) + (IsSet(rule.Clients) ? 1 : 0);

        int where = (IsSet(rule.IpRanges) ? (rule.InvertIpRanges ? 1 : 2) : 0)
            + (rule.Network != NetworkScope.Any ? 1 : 0);

        int what = (rule.MediaType != MediaScope.Any ? 1 : 0)
            + (rule.LibraryIds is { Length: > 0 } ? 1 : 0)
            + (IsSet(rule.VideoCodecs) ? 1 : 0)
            + (rule.MinFileSizeMb is not null || rule.MaxFileSizeMb is not null ? 1 : 0)
            + (rule.MinSourceBitrateMbps is not null || rule.MaxSourceBitrateMbps is not null ? 1 : 0)
            + (rule.MinVideoHeight is not null || rule.MaxVideoHeight is not null ? 1 : 0);

        return new RuleSpecificity(who, where, what);
    }

    /// <inheritdoc />
    public int CompareTo(RuleSpecificity other)
    {
        int c = Who.CompareTo(other.Who);
        if (c != 0)
        {
            return c;
        }

        c = Where.CompareTo(other.Where);
        return c != 0 ? c : What.CompareTo(other.What);
    }

    /// <inheritdoc />
    public override string ToString() => $"{Who}·{Where}·{What}";

    private static bool IsSet(string? value) => !string.IsNullOrWhiteSpace(value);
}
