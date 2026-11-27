using System.Collections.Generic;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// A page of history rows.
/// </summary>
/// <param name="Items">The rows.</param>
/// <param name="TotalCount">How many rows match the filter in total.</param>
public sealed record HistoryPage(IReadOnlyList<DecisionRecord> Items, int TotalCount);
