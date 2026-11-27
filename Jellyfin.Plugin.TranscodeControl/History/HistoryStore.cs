using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// Decision history storage on EF Core + SQLite. Writes come from a single background writer; reads may
/// run concurrently thanks to WAL mode. Each operation uses its own short-lived <see cref="HistoryDbContext"/>.
/// </summary>
public sealed class HistoryStore
{
    private const long SchemaVersion = 1;

    private readonly DbContextOptions<HistoryDbContext> _options;
    private readonly object _initLock = new();
    private bool _initialized;

    /// <summary>
    /// Initializes a new instance of the <see cref="HistoryStore"/> class.
    /// </summary>
    /// <param name="databasePath">The database file path. Its directory is created when needed.</param>
    public HistoryStore(string databasePath)
    {
        DatabasePath = databasePath;
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
            DefaultTimeout = 10,
        }.ToString();

        // Built once: EF Core caches its internal services per options instance.
        _options = new DbContextOptionsBuilder<HistoryDbContext>()
            .UseSqlite(connectionString)
            .Options;
    }

    /// <summary>
    /// Gets the database file path.
    /// </summary>
    public string DatabasePath { get; }

    /// <summary>
    /// Inserts new rows and applies repeat counts to existing ones in a single transaction.
    /// </summary>
    /// <param name="inserts">Rows to insert; their <see cref="DecisionRecord.Id"/> is set on return.</param>
    /// <param name="touches">Existing rows that were repeated: id → (last seen, number of repeats to add).</param>
    public void Write(IReadOnlyList<DecisionRecord> inserts, IReadOnlyDictionary<long, (DateTime LastSeenUtc, int Added)> touches)
    {
        ArgumentNullException.ThrowIfNull(inserts);
        ArgumentNullException.ThrowIfNull(touches);
        if (inserts.Count == 0 && touches.Count == 0)
        {
            return;
        }

        using var db = Open();
        using var transaction = db.Database.BeginTransaction();

        if (inserts.Count > 0)
        {
            db.Decisions.AddRange(inserts);
            db.SaveChanges();
        }

        foreach (var (id, (lastSeen, added)) in touches)
        {
            db.Decisions
                .Where(r => r.Id == id)
                .ExecuteUpdate(s => s
                    .SetProperty(r => r.Count, r => r.Count + added)
                    .SetProperty(r => r.LastSeenUtc, r => r.LastSeenUtc > lastSeen ? r.LastSeenUtc : lastSeen));
        }

        transaction.Commit();

        // Rows are handed back to the batch writer; stop tracking them.
        db.ChangeTracker.Clear();
    }

    /// <summary>
    /// Reads a page of rows, most recently seen first.
    /// </summary>
    /// <param name="query">The filter.</param>
    /// <returns>The page.</returns>
    public HistoryPage Query(HistoryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        using var db = Open();
        var rows = Filter(db.Decisions.AsNoTracking(), query);
        int total = rows.Count();
        var items = rows
            .OrderByDescending(r => r.LastSeenUtc)
            .ThenByDescending(r => r.Id)
            .Skip(Math.Max(0, query.Offset))
            .Take(Math.Clamp(query.Limit, 1, 50_000))
            .ToList();

        return new HistoryPage(items, total);
    }

    /// <summary>
    /// Computes the summary for rows seen since <paramref name="sinceUtc"/>.
    /// </summary>
    /// <param name="sinceUtc">Start of the period.</param>
    /// <returns>The summary.</returns>
    public HistorySummary Summarize(DateTime sinceUtc)
    {
        using var db = Open();
        var period = db.Decisions.AsNoTracking().Where(r => r.LastSeenUtc >= sinceUtc);
        var summary = new HistorySummary();

        foreach (var group in period
            .GroupBy(r => r.Outcome)
            .Select(g => new { Outcome = g.Key, Rows = g.Count(), Decisions = g.Sum(r => r.Count) })
            .ToList())
        {
            summary.Rows[group.Outcome] = group.Rows;
            summary.Decisions[group.Outcome] = group.Decisions;
        }

        var top = period
            .Where(r => r.RuleName != null)
            .GroupBy(r => r.RuleName)
            .Select(g => new { Rule = g.Key, Rows = g.Count() })
            .OrderByDescending(g => g.Rows)
            .FirstOrDefault();
        summary.TopRule = top?.Rule;
        summary.TopRuleCount = top?.Rows ?? 0;

        summary.Users = period.Select(r => r.UserId).Distinct().Count();
        summary.StoredRows = db.Decisions.Count();
        summary.OldestUtc = summary.StoredRows == 0
            ? null
            : db.Decisions.OrderBy(r => r.TimestampUtc).Select(r => r.TimestampUtc).First();

        return summary;
    }

    /// <summary>
    /// Deletes rows older than the retention period and trims the table to <paramref name="maxRows"/>.
    /// </summary>
    /// <param name="retentionDays">Days to keep (0 or less = no age limit).</param>
    /// <param name="maxRows">Maximum rows to keep (0 or less = no row limit).</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns>The number of deleted rows.</returns>
    public int Prune(int retentionDays, int maxRows, DateTime nowUtc)
    {
        using var db = Open();
        int deleted = 0;

        if (retentionDays > 0)
        {
            var cutoff = nowUtc.AddDays(-retentionDays);
            deleted += db.Decisions.Where(r => r.LastSeenUtc < cutoff).ExecuteDelete();
        }

        if (maxRows > 0)
        {
            var overflow = db.Decisions
                .OrderByDescending(r => r.LastSeenUtc)
                .ThenByDescending(r => r.Id)
                .Skip(maxRows)
                .Select(r => r.Id);
            deleted += db.Decisions.Where(r => overflow.Contains(r.Id)).ExecuteDelete();
        }

        if (deleted > 0)
        {
            db.Database.ExecuteSqlRaw("PRAGMA wal_checkpoint(TRUNCATE);");
        }

        return deleted;
    }

    /// <summary>
    /// Deletes all history.
    /// </summary>
    /// <returns>The number of deleted rows.</returns>
    public int Clear()
    {
        using var db = Open();
        int deleted = db.Decisions.ExecuteDelete();
        db.Database.ExecuteSqlRaw("PRAGMA wal_checkpoint(TRUNCATE);");
        db.Database.ExecuteSqlRaw("VACUUM;");
        return deleted;
    }

    private static IQueryable<DecisionRecord> Filter(IQueryable<DecisionRecord> rows, HistoryQuery query)
    {
        if (query.SinceUtc is DateTime since)
        {
            rows = rows.Where(r => r.LastSeenUtc >= since);
        }

        if (query.Outcomes.Count > 0)
        {
            var outcomes = query.Outcomes.Distinct().ToList();
            rows = rows.Where(r => outcomes.Contains(r.Outcome));
        }

        if (query.UserId is Guid userId)
        {
            rows = rows.Where(r => r.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = "%" + EscapeLike(query.Search.Trim()) + "%";
            rows = rows.Where(r =>
                EF.Functions.Like(r.ItemName, pattern, "\\")
                || EF.Functions.Like(r.UserName, pattern, "\\")
                || EF.Functions.Like(r.Client, pattern, "\\")
                || EF.Functions.Like(r.DeviceName, pattern, "\\")
                || EF.Functions.Like(r.MaskedIp, pattern, "\\")
                || EF.Functions.Like(r.RuleName, pattern, "\\")
                || EF.Functions.Like(r.MediaSourceName, pattern, "\\"));
        }

        return rows;
    }

    private static string EscapeLike(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is '%' or '_' or '\\')
            {
                sb.Append('\\');
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    private HistoryDbContext Open()
    {
        EnsureCreated();
        return new HistoryDbContext(_options);
    }

    private void EnsureCreated()
    {
        if (_initialized)
        {
            return;
        }

        lock (_initLock)
        {
            if (_initialized)
            {
                return;
            }

            var directory = Path.GetDirectoryName(DatabasePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using var db = new HistoryDbContext(_options);
            long version = db.Database.SqlQueryRaw<long>("SELECT user_version AS Value FROM pragma_user_version").AsEnumerable().First();
            if (version > SchemaVersion)
            {
                throw new InvalidOperationException($"History database {DatabasePath} has schema version {version}, newer than this plugin supports ({SchemaVersion}).");
            }

            // No-op when the table already exists (including databases created by version 1.2.0.0).
            db.Database.EnsureCreated();
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode = WAL;");
            db.Database.ExecuteSqlRaw("PRAGMA user_version = 1;");
            _initialized = true;
        }
    }
}
