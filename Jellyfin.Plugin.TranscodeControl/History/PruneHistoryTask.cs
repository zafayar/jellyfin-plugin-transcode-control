using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.TranscodeControl.Policy;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// Scheduled task (Dashboard → Scheduled Tasks) that applies the history retention settings.
/// Discovered automatically by Jellyfin because it implements <see cref="IScheduledTask"/>.
/// </summary>
public class PruneHistoryTask : IScheduledTask
{
    private readonly HistoryStore _store;
    private readonly IPolicyConfigurationProvider _configuration;
    private readonly ILogger<PruneHistoryTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PruneHistoryTask"/> class.
    /// </summary>
    /// <param name="store">The history store.</param>
    /// <param name="configuration">The configuration provider.</param>
    /// <param name="logger">The logger.</param>
    public PruneHistoryTask(HistoryStore store, IPolicyConfigurationProvider configuration, ILogger<PruneHistoryTask> logger)
    {
        _store = store;
        _configuration = configuration;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Prune transcode decision history";

    /// <inheritdoc />
    public string Key => "TranscodeControlPruneHistory";

    /// <inheritdoc />
    public string Description => "Deletes Transcode Control history older than the retention period and trims it to the maximum number of rows.";

    /// <inheritdoc />
    public string Category => "Transcode Control";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var configuration = _configuration.Configuration;
        int deleted = _store.Prune(configuration.HistoryRetentionDays, configuration.HistoryMaxRows, DateTime.UtcNow);
        _logger.LogInformation("Pruned {Deleted} Transcode Control history rows", deleted);
        progress.Report(100);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(3).Ticks };
    }
}
