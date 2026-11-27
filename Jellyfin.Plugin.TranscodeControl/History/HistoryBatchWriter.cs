using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// Writes batches of records, collapsing repeats of the same decision that arrive within
/// <see cref="DedupWindow"/> of the previous one into a single row. Clients call PlaybackInfo many
/// times per playback (start, seek, track switch), so without this one movie becomes a dozen rows.
/// Not thread-safe: used by the single background writer only.
/// </summary>
public sealed class HistoryBatchWriter
{
    private readonly HistoryStore _store;
    private readonly Dictionary<string, Recent> _recent = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="HistoryBatchWriter"/> class.
    /// </summary>
    /// <param name="store">The store.</param>
    public HistoryBatchWriter(HistoryStore store)
    {
        _store = store;
    }

    /// <summary>
    /// Gets the window within which identical decisions are collapsed.
    /// </summary>
    public static TimeSpan DedupWindow { get; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Persists a batch.
    /// </summary>
    /// <param name="batch">Records in arrival order.</param>
    public void Write(IReadOnlyList<DecisionRecord> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);

        var inserts = new List<DecisionRecord>();
        var touches = new Dictionary<long, (DateTime LastSeenUtc, int Added)>();

        foreach (var record in batch)
        {
            var key = record.DedupKey;
            if (_recent.TryGetValue(key, out var recent) && record.TimestampUtc - recent.LastSeenUtc <= DedupWindow)
            {
                recent.LastSeenUtc = record.TimestampUtc;
                if (recent.Pending is not null)
                {
                    recent.Pending.Count++;
                    recent.Pending.LastSeenUtc = record.TimestampUtc;
                }
                else
                {
                    touches[recent.Id] = touches.TryGetValue(recent.Id, out var t)
                        ? (record.TimestampUtc, t.Added + 1)
                        : (record.TimestampUtc, 1);
                }

                continue;
            }

            record.Count = 1;
            record.LastSeenUtc = record.TimestampUtc;
            inserts.Add(record);
            _recent[key] = new Recent { Pending = record, LastSeenUtc = record.TimestampUtc };
        }

        try
        {
            _store.Write(inserts, touches);
        }
        catch
        {
            // Nothing from this batch was stored: forget its new rows so later repeats insert afresh.
            foreach (var key in _recent.Where(e => e.Value.Pending is not null).Select(e => e.Key).ToList())
            {
                _recent.Remove(key);
            }

            throw;
        }

        foreach (var entry in _recent.Values.Where(e => e.Pending is not null))
        {
            entry.Id = entry.Pending!.Id;
            entry.Pending = null;
        }

        Expire(batch.Count > 0 ? batch[^1].TimestampUtc : DateTime.UtcNow);
    }

    /// <summary>
    /// Forgets recent rows, e.g. after the history was cleared.
    /// </summary>
    public void Reset() => _recent.Clear();

    private void Expire(DateTime nowUtc)
    {
        foreach (var key in _recent.Where(e => nowUtc - e.Value.LastSeenUtc > DedupWindow).Select(e => e.Key).ToList())
        {
            _recent.Remove(key);
        }
    }

    private sealed class Recent
    {
        public long Id { get; set; }

        public DecisionRecord? Pending { get; set; }

        public DateTime LastSeenUtc { get; set; }
    }
}
