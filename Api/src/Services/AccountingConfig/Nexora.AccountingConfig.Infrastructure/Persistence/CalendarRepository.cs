using Microsoft.EntityFrameworkCore;
using Nexora.AccountingConfig.Application.Calendar;
using Nexora.AccountingConfig.Domain.Calendar;

namespace Nexora.AccountingConfig.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CalendarRepository(AccountingConfigDbContext context) : ICalendarRepository
{
    public async Task<IReadOnlyList<FinancialYear>> ListYearsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.FinancialYears.Include(y => y.Periods).Where(y => y.OrganizationId == organizationId).OrderBy(y => y.StartDate).ToListAsync(cancellationToken);

    public Task<FinancialYear?> GetYearAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.FinancialYears.Include(y => y.Periods).FirstOrDefaultAsync(y => y.OrganizationId == organizationId && y.Id == id, cancellationToken);

    public Task<FinancialYear?> GetLatestYearAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.FinancialYears.Where(y => y.OrganizationId == organizationId).OrderByDescending(y => y.StartDate).FirstOrDefaultAsync(cancellationToken);

    public Task<bool> YearCodeExistsAsync(Guid organizationId, string code, CancellationToken cancellationToken)
    {
        var lower = code.ToLowerInvariant();
        return context.FinancialYears.AnyAsync(y => y.OrganizationId == organizationId && y.Code.ToLower() == lower, cancellationToken);
    }

    public Task<FinancialPeriod?> GetPeriodAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.FinancialPeriods.FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.Id == id, cancellationToken);

    public Task<FinancialPeriod?> GetPeriodForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken) =>
        context.FinancialPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.StartDate <= date && p.EndDate >= date, cancellationToken);

    public async Task<IReadOnlyList<FinancialPeriod>> ListPeriodsAsync(Guid organizationId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var query = context.FinancialPeriods.AsNoTracking().Where(p => p.OrganizationId == organizationId);
        query = from is { } start ? query.Where(p => p.EndDate >= start) : query;
        query = to is { } end ? query.Where(p => p.StartDate <= end) : query;
        return await query.OrderBy(p => p.StartDate).ToListAsync(cancellationToken);
    }

    public Task<bool> AnyEarlierNotClosedAsync(Guid organizationId, DateOnly start, CancellationToken cancellationToken) =>
        context.FinancialPeriods.AnyAsync(p => p.OrganizationId == organizationId && p.StartDate < start && p.Status != PeriodStatuses.Closed, cancellationToken);

    public Task<bool> AnyLaterClosedAsync(Guid organizationId, DateOnly start, CancellationToken cancellationToken) =>
        context.FinancialPeriods.AnyAsync(p => p.OrganizationId == organizationId && p.StartDate > start && p.Status == PeriodStatuses.Closed, cancellationToken);

    public async Task<IReadOnlyList<FinancialPeriodStatusChange>> ListHistoryAsync(Guid periodId, CancellationToken cancellationToken) =>
        await context.FinancialPeriodStatusChanges.AsNoTracking().Where(h => h.PeriodId == periodId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> YearCodesAsync(IReadOnlyCollection<Guid> yearIds, CancellationToken cancellationToken) =>
        await context.FinancialYears.AsNoTracking().Where(y => yearIds.Contains(y.Id)).ToDictionaryAsync(y => y.Id, y => y.Code, cancellationToken);

    public Task<IAsyncDisposable> LockCalendarAsync(Guid organizationId, CancellationToken cancellationToken) =>
        AdvisoryLock.AcquireAsync(context, $"acctcfg.calendar:{organizationId}", cancellationToken);

    public void Add(FinancialYear year) => context.FinancialYears.Add(year);

    public void Add(FinancialPeriodStatusChange change) => context.FinancialPeriodStatusChanges.Add(change);

    public void ExpectVersion(object entity, uint rowVersion) => context.Entry(entity).Property("RowVersion").OriginalValue = rowVersion;
}

/// <summary>
/// A PostgreSQL session advisory lock on the context's own connection, kept open until the lock is released: it spans the
/// rule checks and the outbox commit, which runs on the same connection.
/// </summary>
internal static class AdvisoryLock
{
    public static async Task<IAsyncDisposable> AcquireAsync(AccountingConfigDbContext context, string key, CancellationToken cancellationToken)
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock(hashtextextended({key}, 0))", cancellationToken);
        return new Releaser(context, key);
    }

    private sealed class Releaser(AccountingConfigDbContext context, string key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock(hashtextextended({key}, 0))");
            }
            finally
            {
                await context.Database.CloseConnectionAsync();
            }
        }
    }
}
