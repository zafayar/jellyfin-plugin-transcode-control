using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Mime;
using System.Text;
using Jellyfin.Plugin.TranscodeControl.History;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.TranscodeControl.Api;

/// <summary>
/// Administrative endpoints for the decision history.
/// </summary>
[ApiController]
[Route("TranscodeControl/History")]
[Authorize(Policy = Policies.RequiresElevation)]
public class HistoryController : ControllerBase
{
    private const int MaxExportRows = 50_000;

    private readonly HistoryStore _store;
    private readonly HistoryRecorder _recorder;

    /// <summary>
    /// Initializes a new instance of the <see cref="HistoryController"/> class.
    /// </summary>
    /// <param name="store">The history store.</param>
    /// <param name="recorder">The history recorder.</param>
    public HistoryController(HistoryStore store, HistoryRecorder recorder)
    {
        _store = store;
        _recorder = recorder;
    }

    /// <summary>
    /// Gets a page of decision history, most recently seen first.
    /// </summary>
    /// <param name="days">Only rows seen in the last N days (0 = all).</param>
    /// <param name="outcomes">Comma separated outcomes to include (empty = all).</param>
    /// <param name="userId">Only rows for this user.</param>
    /// <param name="search">Free text matched against item, user, client, device, IP and rule.</param>
    /// <param name="offset">Rows to skip.</param>
    /// <param name="limit">Rows to return (max 500).</param>
    /// <returns>The page.</returns>
    [HttpGet]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<HistoryPage> GetHistory(
        [FromQuery] int days = 7,
        [FromQuery] string? outcomes = null,
        [FromQuery] Guid? userId = null,
        [FromQuery] string? search = null,
        [FromQuery] int offset = 0,
        [FromQuery] int limit = 50)
        => _store.Query(BuildQuery(days, outcomes, userId, search, offset, Math.Clamp(limit, 1, 500)));

    /// <summary>
    /// Gets aggregates for the summary tiles.
    /// </summary>
    /// <param name="days">Period in days (0 = all).</param>
    /// <returns>The summary.</returns>
    [HttpGet("Summary")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<HistorySummary> GetSummary([FromQuery] int days = 7)
    {
        var summary = _store.Summarize(Since(days) ?? DateTime.MinValue.ToUniversalTime());
        summary.Dropped = _recorder.Dropped;
        return summary;
    }

    /// <summary>
    /// Exports the filtered history as CSV.
    /// </summary>
    /// <param name="days">Only rows seen in the last N days (0 = all).</param>
    /// <param name="outcomes">Comma separated outcomes to include (empty = all).</param>
    /// <param name="userId">Only rows for this user.</param>
    /// <param name="search">Free text filter.</param>
    /// <returns>A CSV file.</returns>
    [HttpGet("Export")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult Export(
        [FromQuery] int days = 7,
        [FromQuery] string? outcomes = null,
        [FromQuery] Guid? userId = null,
        [FromQuery] string? search = null)
    {
        var page = _store.Query(BuildQuery(days, outcomes, userId, search, 0, MaxExportRows));
        var csv = new StringBuilder();
        csv.AppendLine("first_seen_utc,last_seen_utc,count,stage,outcome,user,client,device,ip,local,item,version,size_mb,bitrate_mbps,video,requested,max_allowed,rule,action,cap_mbps,reason,explanation");
        foreach (var r in page.Items)
        {
            csv.AppendJoin(
                ',',
                Field(r.TimestampUtc.ToString("o", CultureInfo.InvariantCulture)),
                Field(r.LastSeenUtc.ToString("o", CultureInfo.InvariantCulture)),
                Field(r.Count.ToString(CultureInfo.InvariantCulture)),
                Field(r.Stage),
                Field(r.Outcome.ToString()),
                Field(r.UserName),
                Field(r.Client),
                Field(r.DeviceName),
                Field(r.MaskedIp),
                Field(r.IsLocal ? "yes" : "no"),
                Field(r.ItemName),
                Field(r.MediaSourceName),
                Field(r.SizeBytes is long size ? (size / 1024d / 1024d).ToString("0.#", CultureInfo.InvariantCulture) : null),
                Field(r.BitrateBps is int bitrate ? (bitrate / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture) : null),
                Field(r.VideoHeight is int h ? $"{h}p {r.VideoCodec}".Trim() : r.VideoCodec),
                Field(r.Requested.ToString()),
                Field(r.MaxAllowed.ToString()),
                Field(r.RuleName ?? "(default action)"),
                Field(r.Action.ToString()),
                Field(r.BitrateCapBps is int cap ? (cap / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture) : null),
                Field(r.Reason),
                Field(r.Explanation));
            csv.AppendLine();
        }

        var fileName = $"transcode-history-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv";
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv", fileName);
    }

    /// <summary>
    /// Deletes all history.
    /// </summary>
    /// <returns>The number of deleted rows.</returns>
    [HttpDelete]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<int> Clear()
    {
        int deleted = _store.Clear();
        _recorder.ResetDeduplication();
        return deleted;
    }

    private static HistoryQuery BuildQuery(int days, string? outcomes, Guid? userId, string? search, int offset, int limit)
    {
        var parsed = new List<DecisionOutcome>();
        foreach (var token in (outcomes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<DecisionOutcome>(token, ignoreCase: true, out var outcome))
            {
                parsed.Add(outcome);
            }
        }

        return new HistoryQuery
        {
            SinceUtc = Since(days),
            Outcomes = parsed,
            UserId = userId,
            Search = search,
            Offset = offset,
            Limit = limit,
        };
    }

    private static DateTime? Since(int days) => days > 0 ? DateTime.UtcNow.AddDays(-days) : null;

    // RFC 4180 quoting, plus neutralising leading formula characters so a crafted device or item
    // name cannot execute as a spreadsheet formula when the export is opened.
    private static string Field(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
    }
}
