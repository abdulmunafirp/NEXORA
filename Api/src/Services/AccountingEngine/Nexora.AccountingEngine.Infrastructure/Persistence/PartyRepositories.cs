using Microsoft.EntityFrameworkCore;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.BuildingBlocks.Infrastructure.Persistence;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyRepository(AccountingEngineDbContext context) : IPartyRepository
{
    private static readonly SortMap<Party> Sort = new SortMap<Party>()
        .Add(PartySortFields.Code, p => p.Code)
        .Add(PartySortFields.Name, p => p.Name)
        .Add(PartySortFields.PartyType, p => p.PartyType)
        .Add(PartySortFields.Active, p => p.Active);

    public Task<Party?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Parties.Include(p => p.Addresses).Include(p => p.ControlAccounts).FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.Id == id, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, Party>> GetManyAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? new Dictionary<Guid, Party>()
            : await context.Parties.AsNoTracking().Where(p => p.OrganizationId == organizationId && ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);

    public Task<bool> CodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = code.ToLowerInvariant();
        return context.Parties.AnyAsync(p => p.OrganizationId == organizationId && p.Code.ToLower() == lower && (exceptId == null || p.Id != exceptId), cancellationToken);
    }

    public async Task<IReadOnlyList<Party>> ListActiveAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Parties.AsNoTracking().Include(p => p.ControlAccounts).Where(p => p.OrganizationId == organizationId && p.Active).OrderBy(p => p.Code).Take(5000).ToListAsync(cancellationToken);

    public async Task<bool> IsUsedAsync(Guid partyId, CancellationToken cancellationToken) =>
        await context.JournalLines.AnyAsync(l => l.PartyId == partyId, cancellationToken)
        || await context.OpenItems.IgnoreDataScope().AnyAsync(i => i.PartyId == partyId, cancellationToken);

    public async Task<PagedResult<Party>> SearchAsync(PartySearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = context.Parties.AsNoTracking().Where(p => p.OrganizationId == search.OrganizationId);
        if (SearchPatterns.Contains(search.Search) is { } text)
        {
            query = query.Where(p => EF.Functions.ILike(p.Code, text, "\\") || EF.Functions.ILike(p.Name, text, "\\") || EF.Functions.ILike(p.Category ?? string.Empty, text, "\\"));
        }

        query = search.PartyType is { } type ? query.Where(p => p.PartyType == type) : query;
        query = search.Category is { Length: > 0 } category ? query.Where(p => p.Category != null && p.Category.ToLower() == category.ToLower()) : query;
        query = search.Active is { } active ? query.Where(p => p.Active == active) : query;
        var total = await query.LongCountAsync(cancellationToken);
        var items = await Sort.Apply(query, search.SortBy, PartySortFields.Code, search.Descending)
            .ThenBy(p => p.Id)
            .Skip(PagingLimits.Skip(search.PageNumber, search.PageSize))
            .Take(search.PageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<Party>(items, search.PageNumber, search.PageSize, total);
    }

    public async Task<IReadOnlyDictionary<Guid, PartyBalance>> BalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken)
    {
        if (partyIds.Count == 0)
        {
            return new Dictionary<Guid, PartyBalance>();
        }

        var rows = await context.OpenItems.AsNoTracking()
            .Where(i => i.OrganizationId == organizationId && partyIds.Contains(i.PartyId) && i.Status != OpenItemStatuses.Reversed)
            .GroupBy(i => i.PartyId)
            .Select(g => new
            {
                PartyId = g.Key,
                Balance = g.Sum(i => i.Side == OpenItemSides.Debit ? i.OpenAmount : -i.OpenAmount),
                Open = g.Count(i => i.OpenAmount > 0),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.PartyId, r => new PartyBalance(r.Balance, r.Open));
    }

    public async Task<IReadOnlyList<AddressType>> ListAddressTypesAsync(CancellationToken cancellationToken) =>
        await context.Set<AddressType>().AsNoTracking().OrderBy(t => t.SortOrder).ToListAsync(cancellationToken);

    public void Add(Party party) => context.Parties.Add(party);

    public void RemoveAddresses(IEnumerable<Address> addresses) => context.Set<Address>().RemoveRange(addresses);

    public void ExpectVersion(Party party, uint rowVersion) => context.Entry(party).Property(nameof(Party.RowVersion)).OriginalValue = rowVersion;
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OpenItemRepository(AccountingEngineDbContext context) : IOpenItemRepository
{
    public void Add(OpenItem item) => context.OpenItems.Add(item);

    public async Task<IReadOnlyList<OpenItem>> ListForJournalAsync(Guid journalId, CancellationToken cancellationToken) =>
        await context.OpenItems.IgnoreDataScope().Where(i => i.JournalId == journalId).ToListAsync(cancellationToken);

    public async Task<PagedResult<OpenItem>> SearchAsync(OpenItemSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = context.OpenItems.AsNoTracking().Where(i => i.OrganizationId == search.OrganizationId);
        query = search.PartyId is { } party ? query.Where(i => i.PartyId == party) : query;
        query = search.LedgerAccountId is { } account ? query.Where(i => i.LedgerAccountId == account) : query;
        query = search.Statuses is { Count: > 0 } statuses ? query.Where(i => statuses.Contains(i.Status)) : query;
        query = search.Side is { } side ? query.Where(i => i.Side == side) : query;
        query = search.DueBefore is { } due ? query.Where(i => i.DueDate <= due) : query;
        var total = await query.LongCountAsync(cancellationToken);
        var items = await query.OrderBy(i => i.DueDate).ThenBy(i => i.DocumentDate).ThenBy(i => i.JournalNumber).ThenBy(i => i.Id)
            .Skip(PagingLimits.Skip(search.PageNumber, search.PageSize))
            .Take(search.PageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<OpenItem>(items, search.PageNumber, search.PageSize, total);
    }

    public async Task<decimal> LedgerOpeningAsync(Guid organizationId, Guid partyId, Guid? accountId, DateOnly before, CancellationToken cancellationToken) =>
        await PartyLines(organizationId, partyId, accountId).Where(x => x.Entry.PostingDate < before).SumAsync(x => x.Entry.BaseDebit - x.Entry.BaseCredit, cancellationToken);

    public async Task<IReadOnlyList<PartyLedgerRow>> LedgerAsync(Guid organizationId, Guid partyId, Guid? accountId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await PartyLines(organizationId, partyId, accountId)
            .Where(x => x.Entry.PostingDate >= from && x.Entry.PostingDate <= to)
            .OrderBy(x => x.Entry.PostingDate).ThenBy(x => x.Entry.JournalNumber).ThenBy(x => x.Entry.LineNo)
            .Select(x => new PartyLedgerRow(x.Entry.PostingDate, x.Entry.JournalNumber, x.Entry.JournalType, x.Entry.JournalId, x.Entry.LedgerAccountId, x.Line.DocumentRef,
                x.Entry.Description, x.Entry.BaseDebit, x.Entry.BaseCredit))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OpenItemVerifyRow>> VerifyAsync(Guid organizationId, Guid? accountId, CancellationToken cancellationToken)
    {
        var lines = from entry in context.GlEntries.AsNoTracking()
                    join line in context.JournalLines.AsNoTracking() on entry.JournalLineId equals line.Id
                    where entry.OrganizationId == organizationId && (accountId == null || entry.LedgerAccountId == accountId)
                    select new { entry.LedgerAccountId, line.PartyId, Amount = entry.BaseDebit - entry.BaseCredit };
        // Phase 4 C11b (O27): the party-account subquery filters by the company too, through its GL rows (journal lines carry no
        // organisation) – defence in depth; the same result for correct data.
        var partyAccounts = (from partyEntry in context.GlEntries.AsNoTracking()
                             join partyLine in context.JournalLines.AsNoTracking() on partyEntry.JournalLineId equals partyLine.Id
                             where partyEntry.OrganizationId == organizationId && partyLine.PartyId != null
                             select partyEntry.LedgerAccountId).Distinct();
        var gl = await lines.Where(l => partyAccounts.Contains(l.LedgerAccountId))
            .GroupBy(l => l.LedgerAccountId)
            .Select(g => new
            {
                AccountId = g.Key,
                Party = g.Where(l => l.PartyId != null).Sum(l => l.Amount),
                Unassigned = g.Where(l => l.PartyId == null).Sum(l => l.Amount),
            })
            .ToListAsync(cancellationToken);
        var open = await context.OpenItems.AsNoTracking()
            .Where(i => i.OrganizationId == organizationId && i.Status != OpenItemStatuses.Reversed && (accountId == null || i.LedgerAccountId == accountId))
            .GroupBy(i => i.LedgerAccountId)
            .Select(g => new { AccountId = g.Key, Balance = g.Sum(i => i.Side == OpenItemSides.Debit ? i.OpenAmount : -i.OpenAmount) })
            .ToDictionaryAsync(g => g.AccountId, g => g.Balance, cancellationToken);
        return gl.Select(g => new OpenItemVerifyRow(g.AccountId, g.Party, open.GetValueOrDefault(g.AccountId), g.Unassigned))
            .Concat(open.Where(o => gl.All(g => g.AccountId != o.Key)).Select(o => new OpenItemVerifyRow(o.Key, 0, o.Value, 0)))
            .ToList();
    }

    private IQueryable<PartyLine> PartyLines(Guid organizationId, Guid partyId, Guid? accountId) =>
        from entry in context.GlEntries.AsNoTracking()
        join line in context.JournalLines.AsNoTracking() on entry.JournalLineId equals line.Id
        where entry.OrganizationId == organizationId && line.PartyId == partyId && (accountId == null || entry.LedgerAccountId == accountId)
        select new PartyLine { Entry = entry, Line = line };

    /// <summary>A GL row with its journal line (member-init projection, so later filters still translate to SQL).</summary>
    private sealed class PartyLine
    {
        public required Domain.Ledger.GlEntry Entry { get; init; }

        public required JournalLine Line { get; init; }
    }
}
