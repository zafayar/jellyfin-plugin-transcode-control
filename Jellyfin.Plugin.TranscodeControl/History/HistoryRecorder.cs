using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Jellyfin.Plugin.TranscodeControl.Policy;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// Accepts decisions from request threads and writes them to the <see cref="HistoryStore"/> on a
/// background task, so playback never waits on disk I/O. When the queue is full, records are dropped
/// (and counted) rather than blocking.
/// </summary>
public sealed class HistoryRecorder : BackgroundService
{
    private const int QueueCapacity = 10_000;
    private const int MaxBatch = 500;

    private readonly Channel<DecisionRecord> _queue = Channel.CreateBounded<DecisionRecord>(
        new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    private readonly HistoryBatchWriter _writer;
    private readonly ILogger<HistoryRecorder> _logger;
    private long _dropped;
    private int _resetRequested;
    private DateTime _lastDropWarning = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="HistoryRecorder"/> class.
    /// </summary>
    /// <param name="store">The history store.</param>
    /// <param name="logger">The logger.</param>
    public HistoryRecorder(HistoryStore store, ILogger<HistoryRecorder> logger)
    {
        _writer = new HistoryBatchWriter(store);
        _logger = logger;
    }

    /// <summary>
    /// Gets the number of records dropped since start because the queue was full.
    /// </summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>
    /// Queues a decision for storage. Never blocks.
    /// </summary>
    /// <param name="context">The playback context.</param>
    /// <param name="decision">The policy decision.</param>
    /// <param name="kind">What the server would have had to do.</param>
    /// <param name="stage">Where the decision was made.</param>
    /// <param name="outcome">The outcome.</param>
    /// <param name="reason">The denial reason, if any.</param>
    public void Record(PlaybackContext context, PolicyDecision decision, TranscodeKind kind, string stage, DecisionOutcome outcome, string? reason)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(decision);

        var record = new DecisionRecord
        {
            TimestampUtc = DateTime.UtcNow,
            Stage = stage,
            Outcome = outcome,
            UserId = context.UserId,
            UserName = context.UserName,
            Client = context.Client,
            DeviceName = context.DeviceName,
            DeviceId = context.DeviceId,
            MaskedIp = IpMasker.Mask(context.RemoteIp),
            IsLocal = context.IsLocal,
            ItemId = context.ItemId,
            ItemName = context.ItemName,
            MediaSourceName = context.MediaSourceName,
            SizeBytes = context.SizeBytes,
            BitrateBps = context.BitrateBps,
            VideoHeight = context.VideoHeight,
            VideoCodec = context.VideoCodec,
            Requested = kind,
            MaxAllowed = decision.MaxAllowedKind,
            RuleId = decision.MatchedRule?.Id,
            RuleName = decision.MatchedRule?.Name,
            Action = decision.Action,
            BitrateCapBps = decision.BitrateCapBps,
            Explanation = decision.Explanation,
            Reason = string.IsNullOrEmpty(reason) ? null : reason,
        };

        if (!_queue.Writer.TryWrite(record))
        {
            Interlocked.Increment(ref _dropped);
            var now = DateTime.UtcNow;
            if (now - _lastDropWarning > TimeSpan.FromMinutes(5))
            {
                _lastDropWarning = now;
                _logger.LogWarning("Transcode Control history queue is full; decisions are being dropped ({Dropped} so far)", Dropped);
            }
        }
    }

    /// <summary>
    /// Tells the writer to forget recently written rows (call after clearing the history).
    /// </summary>
    public void ResetDeduplication() => Interlocked.Exchange(ref _resetRequested, 1);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<DecisionRecord>(MaxBatch);
        var reader = _queue.Reader;
        try
        {
            while (await reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
            {
                while (batch.Count < MaxBatch && reader.TryRead(out var record))
                {
                    batch.Add(record);
                }

                Flush(batch);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down: persist whatever is still queued.
            while (reader.TryRead(out var record))
            {
                batch.Add(record);
            }

            Flush(batch);
        }
    }

    private void Flush(List<DecisionRecord> batch)
    {
        if (Interlocked.Exchange(ref _resetRequested, 0) == 1)
        {
            _writer.Reset();
        }

        if (batch.Count == 0)
        {
            return;
        }

        try
        {
            _writer.Write(batch);
        }
#pragma warning disable CA1031 // History is best effort; never crash the server over it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _logger.LogError(ex, "Failed to write {Count} Transcode Control history records", batch.Count);
        }

        batch.Clear();
    }
}
