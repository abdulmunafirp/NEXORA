using Microsoft.EntityFrameworkCore;
using Nexora.AccountingEngine.Application.Ledger;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>
/// General ledger and balance reads (PostingEngine.md §1.5) through EF, so the data-scope filters of
/// <see cref="Domain.Ledger.GlEntry"/> and <see cref="Domain.Ledger.AccountBalance"/> apply. Indexes: <c>ix_gl_entries_ledger</c>,
/// <c>ix_account_balances_organization_id_period_end_date</c> (design §4.3).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class LedgerReader(AccountingEngineDbContext context) : ILedgerReader
{
    public async Task<IReadOnlyList<AccountTotal>> TotalsThroughAsync(Guid organizationId, Guid? accountId, Guid? unitId, DateOnly through, CancellationToken cancellationToken)
    {
        var balances = Balances(organizationId, accountId, unitId);
        var whole = await balances.Where(b => b.PeriodEndDate <= through)
            .GroupBy(b => b.LedgerAccountId)
            .Select(g => new AccountTotal(g.Key, g.Sum(b => b.DebitTotal), g.Sum(b => b.CreditTotal)))
            .ToListAsync(cancellationToken);
        // The period containing the date: its rows up to the date come from the GL (the balance row knows the period end).
        var partial = await (
            from e in Entries(organizationId, accountId, unitId).Where(e => e.PostingDate <= through)
            join b in balances on new { e.LedgerAccountId, e.PeriodId, e.OrganizationUnitId } equals new { b.LedgerAccountId, b.PeriodId, b.OrganizationUnitId }
            where b.PeriodEndDate > through
            group e by e.LedgerAccountId into g
            select new AccountTotal(g.Key, g.Sum(e => e.BaseDebit), g.Sum(e => e.BaseCredit))).ToListAsync(cancellationToken);
        return whole.Concat(partial).GroupBy(t => t.AccountId).Select(g => new AccountTotal(g.Key, g.Sum(t => t.Debit), g.Sum(t => t.Credit))).ToList();
    }

    public async Task<IReadOnlyList<AccountTotal>> PeriodTotalsAsync(Guid organizationId, Guid periodId, Guid? unitId, CancellationToken cancellationToken) =>
        await Balances(organizationId, null, unitId).Where(b => b.PeriodId == periodId)
            .GroupBy(b => b.LedgerAccountId)
            .Select(g => new AccountTotal(g.Key, g.Sum(b => b.DebitTotal), g.Sum(b => b.CreditTotal)))
            .ToListAsync(cancellationToken);

    public async Task<LedgerLinePage> LinesAsync(LedgerLineQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var range = Entries(query.OrganizationId, query.AccountId, query.UnitId).Where(e => e.PostingDate >= query.From && e.PostingDate <= query.To);
        var ordered = range.OrderBy(e => e.PostingDate).ThenBy(e => e.JournalNumber).ThenBy(e => e.LineNo).ThenBy(e => e.Id);
        var total = await range.LongCountAsync(cancellationToken);
        var sums = await range.GroupBy(_ => 1).Select(g => new { Debit = g.Sum(e => e.BaseDebit), Credit = g.Sum(e => e.BaseCredit) }).FirstOrDefaultAsync(cancellationToken);
        var skip = PagingLimits.Skip(query.PageNumber, query.PageSize);
        var before = skip == 0 ? 0m : await ordered.Take(skip).Select(e => e.BaseDebit - e.BaseCredit).SumAsync(cancellationToken);
        var rows = await ordered.Skip(skip).Take(query.PageSize).ToListAsync(cancellationToken);
        return new LedgerLinePage(rows, total, before, sums?.Debit ?? 0, sums?.Credit ?? 0);
    }

    public async Task<(IReadOnlyList<BalanceDifference> Differences, int CheckedRows)> VerifyAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var gl = await Entries(organizationId, null, null)
            .GroupBy(e => new { e.LedgerAccountId, e.PeriodId, e.OrganizationUnitId })
            .Select(g => new { g.Key.LedgerAccountId, g.Key.PeriodId, g.Key.OrganizationUnitId, Debit = g.Sum(e => e.BaseDebit), Credit = g.Sum(e => e.BaseCredit) })
            .ToListAsync(cancellationToken);
        var balances = await Balances(organizationId, null, null).ToListAsync(cancellationToken);
        var glByKey = gl.ToDictionary(g => (g.LedgerAccountId, g.PeriodId, g.OrganizationUnitId));
        var differences = balances
            .Select(b => (b, g: glByKey.GetValueOrDefault((b.LedgerAccountId, b.PeriodId, b.OrganizationUnitId))))
            .Where(x => x.g is null || x.g.Debit != x.b.DebitTotal || x.g.Credit != x.b.CreditTotal)
            .Select(x => new BalanceDifference(x.b.LedgerAccountId, x.b.PeriodId, x.b.OrganizationUnitId, x.b.DebitTotal, x.b.CreditTotal, x.g?.Debit ?? 0, x.g?.Credit ?? 0))
            .ToList();
        var balanceKeys = balances.Select(b => (b.LedgerAccountId, b.PeriodId, b.OrganizationUnitId)).ToHashSet();
        differences.AddRange(gl.Where(g => !balanceKeys.Contains((g.LedgerAccountId, g.PeriodId, g.OrganizationUnitId)))
            .Select(g => new BalanceDifference(g.LedgerAccountId, g.PeriodId, g.OrganizationUnitId, 0, 0, g.Debit, g.Credit)));
        return (differences, balances.Count);
    }

    private IQueryable<Domain.Ledger.AccountBalance> Balances(Guid organizationId, Guid? accountId, Guid? unitId)
    {
        var query = context.AccountBalances.AsNoTracking().Where(b => b.OrganizationId == organizationId);
        query = accountId is { } account ? query.Where(b => b.LedgerAccountId == account) : query;
        return unitId is { } unit ? query.Where(b => b.OrganizationUnitId == unit) : query;
    }

    private IQueryable<Domain.Ledger.GlEntry> Entries(Guid organizationId, Guid? accountId, Guid? unitId)
    {
        var query = context.GlEntries.AsNoTracking().Where(e => e.OrganizationId == organizationId);
        query = accountId is { } account ? query.Where(e => e.LedgerAccountId == account) : query;
        return unitId is { } unit ? query.Where(e => e.OrganizationUnitId == unit) : query;
    }
}
