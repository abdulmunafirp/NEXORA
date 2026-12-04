using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.Audit.Domain.AuditRecords;
using Nexora.BuildingBlocks.Infrastructure;

namespace Nexora.Audit.Infrastructure.Persistence;

/// <summary>Audit retention and partition settings (section <c>Audit</c>, AuditTrail.md §1.4).</summary>
public sealed class AuditMaintenanceOptions
{
    public const string SectionName = "Audit";

    /// <summary>Whole months kept before a partition may be dropped (Q5: 84 = 7 years).</summary>
    public int RetentionMonths { get; set; } = 84;

    /// <summary>Drop partitions older than the retention period. Off by default.</summary>
    public bool PartitionMaintenanceEnabled { get; set; }

    /// <summary>Monthly partitions created ahead of the current month.</summary>
    public int PartitionsAhead { get; set; } = 2;

    /// <summary>Hours between maintenance runs (the first run is at startup).</summary>
    public int IntervalHours { get; set; } = 24;
}

/// <summary>
/// Daily partition maintenance on the owner connection (<c>ConnectionStrings:DatabaseOwner</c>):
/// creates the coming months' partitions and, when enabled, drops whole partitions older than the retention period
/// after recording a chain checkpoint and an <c>audit.partition.dropped</c> record in the same transaction.
/// The runtime login has no DDL rights, so without the owner connection the job only logs a warning.
/// </summary>
public sealed partial class AuditPartitionMaintenanceService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IOptions<AuditMaintenanceOptions> options,
    TimeProvider timeProvider,
    ILogger<AuditPartitionMaintenanceService> logger) : BackgroundService
{
    private const string PartitionPrefix = "audit_records_y";
    private const string DefaultPartition = "audit_records_default";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        using var timer = new PeriodicTimer(TimeSpan.FromHours(Math.Max(1, settings.IntervalHours)), timeProvider);
        do
        {
            try
            {
                await RunOnceAsync(settings, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogMaintenanceFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>One maintenance pass (also used at startup).</summary>
    public async Task RunOnceAsync(AuditMaintenanceOptions settings, CancellationToken cancellationToken)
    {
        var ownerConnection = configuration.GetConnectionString(InfrastructureServiceCollectionExtensions.ConnectionStringNames.DatabaseOwner);
        if (string.IsNullOrWhiteSpace(ownerConnection))
        {
            LogNoOwnerConnection(logger);
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        context.Database.SetConnectionString(ownerConnection);

        var currentMonth = MonthStart(timeProvider.GetUtcNow());
        for (var i = 0; i <= Math.Max(0, settings.PartitionsAhead); i++)
        {
            await EnsurePartitionAsync(context, currentMonth.AddMonths(i), cancellationToken);
        }

        var stray = await context.Database
            .SqlQueryRaw<long>($"SELECT count(*) AS \"Value\" FROM {AuditDbContext.Schema}.{DefaultPartition}")
            .SingleAsync(cancellationToken);
        if (stray > 0)
        {
            LogDefaultPartitionRows(logger, stray);
        }

        if (settings.PartitionMaintenanceEnabled)
        {
            var cutoff = currentMonth.AddMonths(-Math.Max(1, settings.RetentionMonths));
            foreach (var month in await ListPartitionMonthsAsync(context, cancellationToken))
            {
                if (month.AddMonths(1) <= cutoff)
                {
                    await DropPartitionAsync(context, month, cancellationToken);
                }
            }
        }
    }

    private static DateTimeOffset MonthStart(DateTimeOffset value) => new(value.UtcDateTime.Year, value.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero);

    private static string PartitionName(DateTimeOffset month) =>
        string.Create(CultureInfo.InvariantCulture, $"{PartitionPrefix}{month.Year:D4}m{month.Month:D2}");

    private static string Literal(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private async Task EnsurePartitionAsync(AuditDbContext context, DateTimeOffset month, CancellationToken cancellationToken)
    {
        // Names and bounds are generated from integers only (no external input in the SQL).
        var sql = $"CREATE TABLE IF NOT EXISTS {AuditDbContext.Schema}.{PartitionName(month)} " +
                  $"PARTITION OF {AuditDbContext.Schema}.audit_records " +
                  $"FOR VALUES FROM ('{Literal(month)}') TO ('{Literal(month.AddMonths(1))}')";
        await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        LogPartitionEnsured(logger, PartitionName(month));
    }

    private static async Task<IReadOnlyList<DateTimeOffset>> ListPartitionMonthsAsync(AuditDbContext context, CancellationToken cancellationToken)
    {
        var names = await context.Database.SqlQueryRaw<string>(
                """
                SELECT c.relname AS "Value"
                FROM pg_inherits i
                JOIN pg_class c ON c.oid = i.inhrelid
                JOIN pg_class p ON p.oid = i.inhparent
                JOIN pg_namespace n ON n.oid = p.relnamespace
                WHERE n.nspname = 'audit' AND p.relname = 'audit_records'
                """)
            .ToListAsync(cancellationToken);

        var months = new List<DateTimeOffset>();
        foreach (var name in names)
        {
            if (name.StartsWith(PartitionPrefix, StringComparison.Ordinal)
                && DateTime.TryParseExact(name[PartitionPrefix.Length..], "yyyy'm'MM", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var month))
            {
                months.Add(new DateTimeOffset(month, TimeSpan.Zero));
            }
        }

        return months.Order().ToList();
    }

    private async Task DropPartitionAsync(AuditDbContext context, DateTimeOffset month, CancellationToken cancellationToken)
    {
        var name = PartitionName(month);
        var end = month.AddMonths(1);
        var store = new AuditRecordStore(context, timeProvider);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await store.AcquireChainLockAsync(cancellationToken);

        var inPartition = context.AuditRecords.AsNoTracking().Where(r => r.OccurredAt >= month && r.OccurredAt < end);
        var count = await inPartition.LongCountAsync(cancellationToken);
        var tip = await inPartition.OrderByDescending(r => r.SequenceNumber)
            .Select(r => new { r.SequenceNumber, r.RecordHash })
            .FirstOrDefaultAsync(cancellationToken);
        if (tip is not null)
        {
            context.ChainCheckpoints.Add(AuditChainCheckpoint.Create(
                tip.SequenceNumber, tip.RecordHash, AuditChainCheckpoint.ReasonPartitionDropped, timeProvider.GetUtcNow()));
            await context.SaveChangesAsync(cancellationToken);
        }

        // Partition identifiers cannot be SQL parameters; the name is built from integers and checked strictly.
        if (!PartitionNamePattern().IsMatch(name))
        {
            throw new InvalidOperationException($"Refusing to drop unexpected partition name '{name}'.");
        }

        var detachSql = "ALTER TABLE audit.audit_records DETACH PARTITION audit." + name;
        var dropSql = "DROP TABLE audit." + name;
        await context.Database.ExecuteSqlRawAsync(detachSql, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(dropSql, cancellationToken);

        await store.AppendLockedAsync(
            new AuditRecordContent(
                Guid.CreateVersion7(),
                timeProvider.GetUtcNow(),
                "nexora-audit",
                "Platform",
                "audit.partition.dropped",
                "Succeeded",
                UserId: null,
                OrganizationId: null,
                EntityType: "AuditPartition",
                EntityId: name,
                Summary: $"Audit partition {name} dropped by retention ({count} records).",
                PreviousValues: null,
                NewValues: null,
                ClientIp: null,
                UserAgent: null,
                CorrelationId: null,
                Metadata: string.Create(CultureInfo.InvariantCulture, $$"""{"month":"{{month:yyyy-MM}}","records":{{count}},"checkpointSequence":{{tip?.SequenceNumber.ToString(CultureInfo.InvariantCulture) ?? "null"}}}""")),
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        LogPartitionDropped(logger, name, count);
    }

    [System.Text.RegularExpressions.GeneratedRegex("^audit_records_y[0-9]{4}m[0-9]{2}$")]
    private static partial System.Text.RegularExpressions.Regex PartitionNamePattern();

    [LoggerMessage(Level = LogLevel.Warning, Message = "ConnectionStrings:DatabaseOwner is not set; audit partition maintenance is skipped (the runtime login cannot create partitions).")]
    private static partial void LogNoOwnerConnection(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Audit partition {Partition} is present.")]
    private static partial void LogPartitionEnsured(ILogger logger, string partition);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} audit records are in the default partition (occurred outside the monthly partitions).")]
    private static partial void LogDefaultPartitionRows(ILogger logger, long count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Audit partition {Partition} dropped by retention ({Count} records); checkpoint recorded.")]
    private static partial void LogPartitionDropped(ILogger logger, string partition, long count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Audit partition maintenance failed.")]
    private static partial void LogMaintenanceFailed(ILogger logger, Exception exception);
}
