using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// Aggregates for the history summary tiles.
/// </summary>
public sealed class HistorySummary
{
    /// <summary>Gets the number of decisions (including collapsed repeats) per outcome.</summary>
    public Dictionary<DecisionOutcome, int> Decisions { get; } = [];

    /// <summary>Gets the number of rows per outcome.</summary>
    public Dictionary<DecisionOutcome, int> Rows { get; } = [];

    /// <summary>Gets or sets the rule that produced the most rows in the period.</summary>
    public string? TopRule { get; set; }

    /// <summary>Gets or sets how many rows <see cref="TopRule"/> produced.</summary>
    public int TopRuleCount { get; set; }

    /// <summary>Gets or sets the number of distinct users in the period.</summary>
    public int Users { get; set; }

    /// <summary>Gets or sets the total number of stored rows (all time).</summary>
    public int StoredRows { get; set; }

    /// <summary>Gets or sets the oldest stored row (all time).</summary>
    public DateTime? OldestUtc { get; set; }

    /// <summary>Gets or sets the number of records dropped since server start because the write queue was full.</summary>
    public long Dropped { get; set; }
}
