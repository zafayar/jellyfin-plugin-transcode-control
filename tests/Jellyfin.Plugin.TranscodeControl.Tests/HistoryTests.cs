using System;
using System.IO;
using System.Linq;
using System.Net;
using Jellyfin.Plugin.TranscodeControl.History;
using Jellyfin.Plugin.TranscodeControl.Policy;
using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.TranscodeControl.Tests;

public sealed class HistoryTests : IDisposable
{
    private static readonly DateTime _t0 = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid _alice = Guid.NewGuid();
    private static readonly Guid _bob = Guid.NewGuid();
    private static readonly Guid _movie = Guid.NewGuid();

    private readonly string _path = Path.Combine(Path.GetTempPath(), "tc-history-" + Guid.NewGuid().ToString("N"), "history.db");
    private readonly HistoryStore _store;

    public HistoryTests()
    {
        _store = new HistoryStore(_path);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        var directory = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static DecisionRecord Rec(DateTime at, DecisionOutcome outcome = DecisionOutcome.Blocked, Guid? user = null, string device = "dev1", string item = "Dune", string? rule = "Remote 4K") => new()
    {
        TimestampUtc = at,
        LastSeenUtc = at,
        Stage = "PlaybackInfo",
        Outcome = outcome,
        UserId = user ?? _alice,
        UserName = user == _bob ? "bob" : "alice",
        Client = "Jellyfin Web",
        DeviceName = "Firefox",
        DeviceId = device,
        MaskedIp = "203.0.113.x",
        ItemId = _movie,
        ItemName = item,
        MediaSourceName = "Dune 2160p",
        Requested = TranscodeKind.VideoTranscode,
        MaxAllowed = TranscodeKind.AudioTranscode,
        // Stable id per rule name, like real rules which each carry their own Guid.
        RuleId = rule is null ? null : new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(rule))),
        RuleName = rule,
        Explanation = "'Remote 4K' is the only matching rule.",
        Reason = "VideoTranscode is not permitted",
    };

    [Theory]
    [InlineData("203.0.113.77", "203.0.113.x")]
    [InlineData("::ffff:192.168.1.50", "192.168.1.x")]
    [InlineData("2001:db8:aaaa:bbbb:1:2:3:4", "2001:db8:aaaa:bbbb::/64")]
    public void IpMasker_KeepsOnlyTheNetwork(string ip, string expected)
    {
        Assert.Equal(expected, IpMasker.Mask(IPAddress.Parse(ip)));
    }

    [Fact]
    public void IpMasker_Null()
    {
        Assert.Null(IpMasker.Mask(null));
    }

    [Fact]
    public void Store_RoundTripsEveryField()
    {
        var original = Rec(_t0);
        original.SizeBytes = 42L * 1024 * 1024 * 1024;
        original.BitrateBps = 60_000_000;
        original.VideoHeight = 2160;
        original.VideoCodec = "hevc";
        original.BitrateCapBps = 8_000_000;
        original.IsLocal = true;
        _store.Write([original], new System.Collections.Generic.Dictionary<long, (DateTime, int)>());

        var read = Assert.Single(_store.Query(new HistoryQuery()).Items);

        Assert.True(read.Id > 0);
        Assert.Equal(original.TimestampUtc, read.TimestampUtc);
        Assert.Equal(original.Outcome, read.Outcome);
        Assert.Equal(original.UserId, read.UserId);
        Assert.Equal(original.ItemId, read.ItemId);
        Assert.Equal(original.SizeBytes, read.SizeBytes);
        Assert.Equal(original.BitrateBps, read.BitrateBps);
        Assert.Equal(original.VideoHeight, read.VideoHeight);
        Assert.Equal("hevc", read.VideoCodec);
        Assert.Equal(TranscodeKind.VideoTranscode, read.Requested);
        Assert.Equal(TranscodeKind.AudioTranscode, read.MaxAllowed);
        Assert.Equal(8_000_000, read.BitrateCapBps);
        Assert.True(read.IsLocal);
        Assert.Equal("203.0.113.x", read.MaskedIp);
        Assert.Equal(original.Explanation, read.Explanation);
    }

    [Fact]
    public void Store_FiltersAndPages()
    {
        var writer = new HistoryBatchWriter(_store);
        writer.Write([
            Rec(_t0, DecisionOutcome.Blocked, _alice, "d1", "Dune"),
            Rec(_t0.AddMinutes(10), DecisionOutcome.Allowed, _bob, "d2", "Alien"),
            Rec(_t0.AddMinutes(20), DecisionOutcome.Stopped, _alice, "d3", "100%_Real"),
            Rec(_t0.AddDays(-10), DecisionOutcome.Blocked, _bob, "d4", "Old movie"),
        ]);

        Assert.Equal(4, _store.Query(new HistoryQuery()).TotalCount);
        Assert.Equal(3, _store.Query(new HistoryQuery { SinceUtc = _t0.AddDays(-1) }).TotalCount);
        Assert.Equal(3, _store.Query(new HistoryQuery { Outcomes = [DecisionOutcome.Blocked, DecisionOutcome.Stopped] }).TotalCount);
        Assert.Equal(2, _store.Query(new HistoryQuery { UserId = _bob }).TotalCount);
        Assert.Equal("Alien", Assert.Single(_store.Query(new HistoryQuery { Search = "alien" }).Items).ItemName);

        // LIKE wildcards in the search text are literal.
        Assert.Equal("100%_Real", Assert.Single(_store.Query(new HistoryQuery { Search = "%_" }).Items).ItemName);

        // Most recently seen first, paged.
        var page = _store.Query(new HistoryQuery { Offset = 1, Limit = 2 });
        Assert.Equal(4, page.TotalCount);
        Assert.Equal(["Alien", "Dune"], page.Items.Select(i => i.ItemName));
    }

    [Fact]
    public void Writer_CollapsesRepeatsWithinWindow_InOneBatchAndAcrossBatches()
    {
        var writer = new HistoryBatchWriter(_store);
        writer.Write([Rec(_t0), Rec(_t0.AddSeconds(5)), Rec(_t0.AddSeconds(30))]);
        writer.Write([Rec(_t0.AddSeconds(90)), Rec(_t0.AddSeconds(100))]);

        var row = Assert.Single(_store.Query(new HistoryQuery()).Items);
        Assert.Equal(5, row.Count);
        Assert.Equal(_t0, row.TimestampUtc);
        Assert.Equal(_t0.AddSeconds(100), row.LastSeenUtc);
    }

    [Fact]
    public void Writer_WindowSlidesWithEachRepeat_ButGapsStartNewRows()
    {
        var writer = new HistoryBatchWriter(_store);

        // Repeats every 90s keep extending the same row (a long playback); a 5 minute gap starts a new one.
        writer.Write([Rec(_t0), Rec(_t0.AddSeconds(90)), Rec(_t0.AddSeconds(180))]);
        writer.Write([Rec(_t0.AddMinutes(8))]);

        var rows = _store.Query(new HistoryQuery()).Items;
        Assert.Equal(2, rows.Count);
        Assert.Equal([1, 3], rows.Select(r => r.Count));
    }

    [Fact]
    public void Writer_DifferentDecisionsAreNotCollapsed()
    {
        var writer = new HistoryBatchWriter(_store);
        writer.Write([
            Rec(_t0),
            Rec(_t0, outcome: DecisionOutcome.Stopped),
            Rec(_t0, device: "other-device"),
            Rec(_t0, rule: "Another rule"),
        ]);

        Assert.Equal(4, _store.Query(new HistoryQuery()).TotalCount);
    }

    [Fact]
    public void Writer_ResetStartsFreshAfterClear()
    {
        var writer = new HistoryBatchWriter(_store);
        writer.Write([Rec(_t0)]);
        _store.Clear();
        writer.Reset();
        writer.Write([Rec(_t0.AddSeconds(10))]);

        Assert.Equal(1, Assert.Single(_store.Query(new HistoryQuery()).Items).Count);
    }

    [Fact]
    public void Summary_CountsRowsAndRepeatsPerOutcome()
    {
        var writer = new HistoryBatchWriter(_store);
        writer.Write([
            Rec(_t0), Rec(_t0.AddSeconds(5)),
            Rec(_t0, DecisionOutcome.Allowed, _bob, "d2", rule: null),
            Rec(_t0, DecisionOutcome.Stopped, _alice, "d3"),
            Rec(_t0.AddDays(-30), DecisionOutcome.Blocked, _bob, "d4"),
        ]);

        var summary = _store.Summarize(_t0.AddDays(-1));

        Assert.Equal(1, summary.Rows[DecisionOutcome.Blocked]);
        Assert.Equal(2, summary.Decisions[DecisionOutcome.Blocked]);
        Assert.Equal(1, summary.Rows[DecisionOutcome.Stopped]);
        Assert.Equal("Remote 4K", summary.TopRule);
        Assert.Equal(2, summary.TopRuleCount);
        Assert.Equal(2, summary.Users);
        Assert.Equal(4, summary.StoredRows);
        Assert.Equal(_t0.AddDays(-30), summary.OldestUtc);
    }

    [Fact]
    public void Store_OpensDatabasesCreatedByVersion1_2()
    {
        // Schema and a row exactly as the 1.2.0.0 raw-SQL store wrote them.
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        using (var connection = new SqliteConnection("Data Source=" + _path))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "PRAGMA journal_mode = WAL;" +
                "CREATE TABLE decisions (" +
                " id INTEGER PRIMARY KEY AUTOINCREMENT, ts INTEGER NOT NULL, last_seen INTEGER NOT NULL, count INTEGER NOT NULL DEFAULT 1," +
                " stage TEXT NOT NULL, outcome TEXT NOT NULL, user_id TEXT NOT NULL, user_name TEXT, client TEXT, device_name TEXT, device_id TEXT," +
                " ip TEXT, is_local INTEGER NOT NULL, item_id TEXT, item_name TEXT, source_name TEXT, size_bytes INTEGER, bitrate_bps INTEGER," +
                " video_height INTEGER, video_codec TEXT, requested TEXT NOT NULL, max_allowed TEXT NOT NULL, rule_id TEXT, rule_name TEXT," +
                " action TEXT NOT NULL, cap_bps INTEGER, explanation TEXT, reason TEXT);" +
                "CREATE INDEX ix_decisions_last_seen ON decisions (last_seen);" +
                "CREATE INDEX ix_decisions_outcome ON decisions (outcome, last_seen);" +
                "CREATE INDEX ix_decisions_user ON decisions (user_id, last_seen);" +
                "PRAGMA user_version = 1;" +
                "INSERT INTO decisions (ts, last_seen, count, stage, outcome, user_id, user_name, ip, is_local, item_id, item_name, size_bytes, requested, max_allowed, rule_id, rule_name, action, cap_bps)" +
                $" VALUES ({new DateTimeOffset(_t0).ToUnixTimeMilliseconds()}, {new DateTimeOffset(_t0).ToUnixTimeMilliseconds()}, 3, 'PlaybackInfo', 'Blocked', '{_alice:N}', 'alice', '203.0.113.x', 0," +
                $" '{_movie:N}', 'Dune', 1073741824, 'VideoTranscode', 'AudioTranscode', NULL, 'Legacy rule', 'BlockVideoTranscode', 8000000);";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();

        var legacy = Assert.Single(_store.Query(new HistoryQuery()).Items);
        Assert.Equal(_t0, legacy.TimestampUtc);
        Assert.Equal(3, legacy.Count);
        Assert.Equal(DecisionOutcome.Blocked, legacy.Outcome);
        Assert.Equal(_alice, legacy.UserId);
        Assert.Equal(_movie, legacy.ItemId);
        Assert.Null(legacy.RuleId);
        Assert.Equal(1073741824, legacy.SizeBytes);
        Assert.Equal(TranscodeKind.VideoTranscode, legacy.Requested);
        Assert.Equal(8_000_000, legacy.BitrateCapBps);

        // New writes land in the same table, and repeats update the legacy row.
        new HistoryBatchWriter(_store).Write([Rec(_t0.AddMinutes(5), device: "new")]);
        _store.Write([], new System.Collections.Generic.Dictionary<long, (DateTime, int)> { [legacy.Id] = (_t0.AddMinutes(6), 2) });

        var rows = _store.Query(new HistoryQuery()).Items;
        Assert.Equal(2, rows.Count);
        var updated = rows.Single(r => r.Id == legacy.Id);
        Assert.Equal(5, updated.Count);
        Assert.Equal(_t0.AddMinutes(6), updated.LastSeenUtc);
        Assert.Equal(2, _store.Summarize(_t0.AddDays(-1)).Rows[DecisionOutcome.Blocked]);
    }

    [Fact]
    public void Store_TouchNeverMovesLastSeenBackwards()
    {
        var writer = new HistoryBatchWriter(_store);
        writer.Write([Rec(_t0)]);
        var row = Assert.Single(_store.Query(new HistoryQuery()).Items);

        _store.Write([], new System.Collections.Generic.Dictionary<long, (DateTime, int)> { [row.Id] = (_t0.AddMinutes(-5), 1) });

        var after = Assert.Single(_store.Query(new HistoryQuery()).Items);
        Assert.Equal(_t0, after.LastSeenUtc);
        Assert.Equal(2, after.Count);
    }

    [Fact]
    public void Store_RefusesNewerSchema()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        using (var connection = new SqliteConnection("Data Source=" + _path))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99;";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();

        var error = Assert.Throws<InvalidOperationException>(() => _store.Query(new HistoryQuery()));
        Assert.Contains("schema version 99", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Prune_ByAgeThenByRowCount()
    {
        var writer = new HistoryBatchWriter(_store);
        writer.Write(Enumerable.Range(0, 10).Select(i => Rec(_t0.AddMinutes(-i), device: "d" + i)).ToList());
        writer.Write([Rec(_t0.AddDays(-40), device: "ancient")]);

        Assert.Equal(1, _store.Prune(retentionDays: 30, maxRows: 0, nowUtc: _t0));
        Assert.Equal(10, _store.Query(new HistoryQuery()).TotalCount);

        Assert.Equal(6, _store.Prune(retentionDays: 30, maxRows: 4, nowUtc: _t0));
        var kept = _store.Query(new HistoryQuery()).Items;
        Assert.Equal(["d0", "d1", "d2", "d3"], kept.Select(r => r.DeviceId));
    }
}
