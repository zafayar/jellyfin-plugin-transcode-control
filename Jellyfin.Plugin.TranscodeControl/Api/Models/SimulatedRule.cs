using Jellyfin.Plugin.TranscodeControl.Configuration;

namespace Jellyfin.Plugin.TranscodeControl.Api.Models;

/// <summary>
/// How one rule fared in a simulation.
/// </summary>
public class SimulatedRule
{
    /// <summary>
    /// Gets or sets the 1-based position in the list.
    /// </summary>
    public int Position { get; set; }

    /// <summary>
    /// Gets or sets the rule name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the rule priority.
    /// </summary>
    public int Priority { get; set; }

    /// <summary>
    /// Gets or sets the specificity, formatted as who·where·what.
    /// </summary>
    public string Specificity { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the rule action.
    /// </summary>
    public TranscodeAction Action { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether all conditions matched.
    /// </summary>
    public bool Matched { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this rule won.
    /// </summary>
    public bool IsWinner { get; set; }

    /// <summary>
    /// Gets or sets the first condition that did not match.
    /// </summary>
    public string? FailedCondition { get; set; }
}
