using Jellyfin.Plugin.TranscodeControl.Configuration;

namespace Jellyfin.Plugin.TranscodeControl.Policy;

/// <summary>
/// How one rule fared during evaluation.
/// </summary>
/// <param name="Rule">The rule.</param>
/// <param name="Position">Zero-based position in the rule list.</param>
/// <param name="Matched">Whether every condition matched.</param>
/// <param name="FailedCondition">The first condition that did not match (or why the rule was skipped).</param>
/// <param name="Specificity">The rule's specificity.</param>
public sealed record RuleCandidate(TranscodeRule Rule, int Position, bool Matched, string? FailedCondition, RuleSpecificity Specificity);
