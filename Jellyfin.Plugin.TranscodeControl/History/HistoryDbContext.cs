using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// EF Core context for the decision history. The mapping reproduces the schema created by
/// version 1.2.0.0 (table <c>decisions</c>, snake_case columns, times as Unix milliseconds, ids as
/// 32-character hex) so existing databases keep working without a migration.
/// </summary>
public class HistoryDbContext : DbContext
{
    private static readonly ValueConverter<DateTime, long> _unixMs = new(
        v => ToUnixMs(v),
        v => DateTimeOffset.FromUnixTimeMilliseconds(v).UtcDateTime);

    private static readonly ValueConverter<Guid, string> _guidN = new(
        v => v.ToString("N"),
        v => Guid.ParseExact(v, "N"));

    /// <summary>
    /// Initializes a new instance of the <see cref="HistoryDbContext"/> class.
    /// </summary>
    /// <param name="options">The options.</param>
    public HistoryDbContext(DbContextOptions<HistoryDbContext> options)
        : base(options)
    {
    }

    /// <summary>
    /// Gets the decision rows.
    /// </summary>
    public DbSet<DecisionRecord> Decisions => Set<DecisionRecord>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var e = modelBuilder.Entity<DecisionRecord>();
        e.ToTable("decisions");
        e.HasKey(r => r.Id);
        e.Ignore(r => r.DedupKey);

        e.Property(r => r.Id).HasColumnName("id").ValueGeneratedOnAdd();
        e.Property(r => r.TimestampUtc).HasColumnName("ts").HasConversion(_unixMs);
        e.Property(r => r.LastSeenUtc).HasColumnName("last_seen").HasConversion(_unixMs);
        e.Property(r => r.Count).HasColumnName("count");
        e.Property(r => r.Stage).HasColumnName("stage");
        e.Property(r => r.Outcome).HasColumnName("outcome").HasConversion<string>();
        e.Property(r => r.UserId).HasColumnName("user_id").HasConversion(_guidN);
        e.Property(r => r.UserName).HasColumnName("user_name");
        e.Property(r => r.Client).HasColumnName("client");
        e.Property(r => r.DeviceName).HasColumnName("device_name");
        e.Property(r => r.DeviceId).HasColumnName("device_id");
        e.Property(r => r.MaskedIp).HasColumnName("ip");
        e.Property(r => r.IsLocal).HasColumnName("is_local");
        e.Property(r => r.ItemId).HasColumnName("item_id").HasConversion(_guidN);
        e.Property(r => r.ItemName).HasColumnName("item_name");
        e.Property(r => r.MediaSourceName).HasColumnName("source_name");
        e.Property(r => r.SizeBytes).HasColumnName("size_bytes");
        e.Property(r => r.BitrateBps).HasColumnName("bitrate_bps");
        e.Property(r => r.VideoHeight).HasColumnName("video_height");
        e.Property(r => r.VideoCodec).HasColumnName("video_codec");
        e.Property(r => r.Requested).HasColumnName("requested").HasConversion<string>();
        e.Property(r => r.MaxAllowed).HasColumnName("max_allowed").HasConversion<string>();
        e.Property(r => r.RuleId).HasColumnName("rule_id").HasConversion(_guidN);
        e.Property(r => r.RuleName).HasColumnName("rule_name");
        e.Property(r => r.Action).HasColumnName("action").HasConversion<string>();
        e.Property(r => r.BitrateCapBps).HasColumnName("cap_bps");
        e.Property(r => r.Explanation).HasColumnName("explanation");
        e.Property(r => r.Reason).HasColumnName("reason");

        e.HasIndex(r => r.LastSeenUtc).HasDatabaseName("ix_decisions_last_seen");
        e.HasIndex(r => new { r.Outcome, r.LastSeenUtc }).HasDatabaseName("ix_decisions_outcome");
        e.HasIndex(r => new { r.UserId, r.LastSeenUtc }).HasDatabaseName("ix_decisions_user");
    }

    private static long ToUnixMs(DateTime value)
        => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
}
