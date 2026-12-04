using Microsoft.EntityFrameworkCore;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Infrastructure.Persistence;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JournalRepository(AccountingEngineDbContext context) : IJournalRepository
{
    private static readonly SortMap<Journal> Sort = new SortMap<Journal>()
        .Add(JournalSortFields.JournalDate, j => j.JournalDate)
        .Add(JournalSortFields.DraftNumber, j => j.DraftNumber)
        .Add(JournalSortFields.Number, j => j.Number)
        .Add(JournalSortFields.Status, j => j.Status)
        .Add(JournalSortFields.TotalDebit, j => j.TotalDebit);

    public Task<Journal?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.OrganizationId == organizationId && j.Id == id, cancellationToken);

    public Task<Journal?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        context.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == id, cancellationToken);

    public Task<Journal?> FindOpeningAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.Journals.IgnoreDataScope().Include(j => j.Lines).FirstOrDefaultAsync(j => j.OrganizationId == organizationId && j.JournalType == JournalTypes.Opening
            && j.Status != JournalStatuses.Cancelled && j.Status != JournalStatuses.Rejected && j.Status != JournalStatuses.Reversed, cancellationToken);

    public async Task<IReadOnlyDictionary<string, int>> CountPendingByStatusAsync(Guid organizationId, Guid periodId, CancellationToken cancellationToken)
    {
        var pending = JournalStatuses.Pending.ToList();
        return await context.Journals.IgnoreDataScope()
            .Where(j => j.OrganizationId == organizationId && j.PeriodId == periodId && pending.Contains(j.Status))
            .GroupBy(j => j.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);
    }

    public async Task<(bool HasPostings, decimal Balance)> AccountPostingsAsync(Guid organizationId, Guid accountId, CancellationToken cancellationToken)
    {
        var rows = context.GlEntries.IgnoreDataScope().AsNoTracking().Where(e => e.OrganizationId == organizationId && e.LedgerAccountId == accountId);
        return (await rows.AnyAsync(cancellationToken), await rows.SumAsync(e => e.BaseDebit - e.BaseCredit, cancellationToken));
    }

    public Task<int> CountPendingWithAccountAsync(Guid organizationId, Guid accountId, CancellationToken cancellationToken)
    {
        var pending = JournalStatuses.Pending.ToList();
        return context.Journals.IgnoreDataScope()
            .CountAsync(j => j.OrganizationId == organizationId && pending.Contains(j.Status) && j.Lines.Any(l => l.LedgerAccountId == accountId), cancellationToken);
    }

    public async Task<PagedResult<Journal>> SearchAsync(JournalSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = Filter(context.Journals.AsNoTracking().Where(j => j.OrganizationId == search.OrganizationId), search);
        var total = await query.LongCountAsync(cancellationToken);
        var items = await Sort.Apply(query, search.SortBy, JournalSortFields.JournalDate, search.Descending)
            .ThenByDescending(j => j.Id)
            .Skip(PagingLimits.Skip(search.PageNumber, search.PageSize))
            .Take(search.PageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<Journal>(items, search.PageNumber, search.PageSize, total);
    }

    private static IQueryable<Journal> Filter(IQueryable<Journal> query, JournalSearch search)
    {
        if (SearchPatterns.Contains(search.Search) is { } text)
        {
            query = query.Where(j => EF.Functions.ILike(j.DraftNumber, text, "\\") || EF.Functions.ILike(j.Number ?? string.Empty, text, "\\") || EF.Functions.ILike(j.Narration, text, "\\"));
        }

        query = search.Statuses is { Count: > 0 } statuses ? query.Where(j => statuses.Contains(j.Status)) : query;
        query = search.PeriodId is { } period ? query.Where(j => j.PeriodId == period) : query;
        query = search.DateFrom is { } from ? query.Where(j => j.JournalDate >= from) : query;
        query = search.DateTo is { } to ? query.Where(j => j.JournalDate <= to) : query;
        query = search.OrganizationUnitId is { } unit ? query.Where(j => j.OrganizationUnitId == unit) : query;
        query = search.BankAccountId is { } bank ? query.Where(j => j.BankAccountId == bank || j.CounterBankAccountId == bank) : query;
        query = search.PartyId is { } party ? query.Where(j => j.PartyId == party || j.Lines.Any(l => l.PartyId == party)) : query;
        return search.JournalType is { } type ? query.Where(j => j.JournalType == type) : query;
    }

    public async Task<IReadOnlyList<JournalStatusChange>> ListHistoryAsync(Guid journalId, CancellationToken cancellationToken) =>
        await context.JournalStatusChanges.AsNoTracking().Where(h => h.JournalId == journalId).ToListAsync(cancellationToken);

    public async Task<string> NextDraftNumberAsync(CancellationToken cancellationToken)
    {
        var next = await context.Database
            .SqlQuery<long>($"SELECT nextval('engine.journal_draft_number_seq') AS \"Value\"")
            .SingleAsync(cancellationToken);
        return $"DR-{next:000000}";
    }

    public void Add(Journal journal) => context.Journals.Add(journal);

    public void Add(JournalStatusChange change) => context.JournalStatusChanges.Add(change);

    public Task ReloadAsync(Journal journal, CancellationToken cancellationToken) => context.Entry(journal).ReloadAsync(cancellationToken);

    public void ExpectVersion(Journal journal, uint rowVersion) => context.Entry(journal).Property(nameof(Journal.RowVersion)).OriginalValue = rowVersion;
}
