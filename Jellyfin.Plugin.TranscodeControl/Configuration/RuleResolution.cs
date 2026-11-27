namespace Jellyfin.Plugin.TranscodeControl.Configuration;

/// <summary>
/// How the winning rule is chosen when several rules with the same priority match.
/// Rule order is always the final tie-breaker.
/// </summary>
public enum RuleResolution
{
    /// <summary>
    /// The rule with the narrowest conditions wins: rules about who (users, clients) beat rules about
    /// where (IP ranges, network), which beat rules about what (media conditions).
    /// </summary>
    MostSpecific = 0,

    /// <summary>
    /// The rule with the strictest action wins (deny overrides).
    /// </summary>
    MostRestrictive = 1,

    /// <summary>
    /// The rule with the most lenient action wins (allow overrides).
    /// </summary>
    MostPermissive = 2,

    /// <summary>
    /// The first matching rule in list order wins (classic firewall behaviour).
    /// </summary>
    FirstMatch = 3,
}
