using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// Filter for reading history.
/// </summary>
public sealed record HistoryQuery
{
    /// <summary>Gets only rows last seen at or after this time.</summary>
    public DateTime? SinceUtc { get; init; }

    /// <summary>Gets the outcomes to include (empty = all).</summary>
    public IReadOnlyCollection<DecisionOutcome> Outcomes { get; init; } = [];

    /// <summary>Gets the user to filter on.</summary>
    public Guid? UserId { get; init; }

    /// <summary>Gets free text matched against item, user, client, device, IP and rule.</summary>
    public string? Search { get; init; }

    /// <summary>Gets the number of rows to skip.</summary>
    public int Offset { get; init; }

    /// <summary>Gets the maximum number of rows to return.</summary>
    public int Limit { get; init; } = 50;
}
