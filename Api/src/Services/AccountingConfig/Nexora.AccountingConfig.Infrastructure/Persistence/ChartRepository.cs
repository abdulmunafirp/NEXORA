using Microsoft.EntityFrameworkCore;
using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.AccountingConfig.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ChartRepository(AccountingConfigDbContext context) : IChartRepository
{
    private static readonly SortMap<LedgerAccount> AccountSort = new SortMap<LedgerAccount>()
        .Add(LedgerAccountSortFields.Code, a => a.Code)
        .Add(LedgerAccountSortFields.Name, a => a.Name)
        .Add(LedgerAccountSortFields.AccountType, a => a.AccountTypeCode)
        .Add(LedgerAccountSortFields.Active, a => a.Active);

    public async Task<IReadOnlyList<AccountType>> ListAccountTypesAsync(CancellationToken cancellationToken) =>
        await context.AccountTypes.AsNoTracking().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StatementClassification>> ListClassificationsAsync(CancellationToken cancellationToken) =>
        await context.StatementClassifications.AsNoTracking().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AccountGroup>> ListGroupsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.AccountGroups.Where(g => g.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<AccountGroup?> GetGroupAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.AccountGroups.FirstOrDefaultAsync(g => g.OrganizationId == organizationId && g.Id == id, cancellationToken);

    public Task<bool> YearCloseUsedAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.FinancialYears.AnyAsync(y => y.OrganizationId == organizationId && y.Status != Domain.Calendar.YearStatuses.Open, cancellationToken);

    public async Task<IReadOnlyList<LedgerAccount>> ListAccountsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.LedgerAccounts.Where(a => a.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<LedgerAccount?> GetAccountAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.LedgerAccounts.FirstOrDefaultAsync(a => a.OrganizationId == organizationId && a.Id == id, cancellationToken);

    public async Task<IReadOnlyList<LedgerAccount>> GetAccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await context.LedgerAccounts.AsNoTracking().Where(a => a.OrganizationId == organizationId && ids.Contains(a.Id)).ToListAsync(cancellationToken);

    public async Task<PagedResult<LedgerAccount>> SearchAccountsAsync(LedgerAccountSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = Filter(context.LedgerAccounts.AsNoTracking().Where(a => a.OrganizationId == search.OrganizationId), search);
        var total = await query.LongCountAsync(cancellationToken);
        var items = await AccountSort.Apply(query, search.SortBy, LedgerAccountSortFields.Code, search.Descending)
            .ThenBy(a => a.Id)
            .Skip(PagingLimits.Skip(search.PageNumber, search.PageSize))
            .Take(search.PageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<LedgerAccount>(items, search.PageNumber, search.PageSize, total);
    }

    private IQueryable<LedgerAccount> Filter(IQueryable<LedgerAccount> query, LedgerAccountSearch search)
    {
        if (SearchPatterns.Contains(search.Search) is { } text)
        {
            query = query.Where(a => EF.Functions.ILike(a.Code, text, "\\") || EF.Functions.ILike(a.Name, text, "\\"));
        }

        if (search.GroupPath is { } path)
        {
            var groupIds = context.AccountGroups.Where(g => g.OrganizationId == search.OrganizationId && g.Path.StartsWith(path)).Select(g => g.Id);
            query = query.Where(a => groupIds.Contains(a.GroupId));
        }

        query = search.AccountTypeCode is { } type ? query.Where(a => a.AccountTypeCode == type) : query;
        query = search.StatementClassificationCode is { } classification ? query.Where(a => a.StatementClassificationCode == classification) : query;
        query = search.ControlKind is { } kind ? query.Where(a => a.ControlKind == kind) : query;
        query = search.Active is { } active ? query.Where(a => a.Active == active) : query;
        return search.IsPostingAllowed is { } posting ? query.Where(a => a.IsPostingAllowed == posting) : query;
    }

    public async Task<bool> CodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = code.ToLowerInvariant();
        return await context.AccountGroups.AnyAsync(g => g.OrganizationId == organizationId && g.Code.ToLower() == lower && g.Id != exceptId, cancellationToken)
            || await context.LedgerAccounts.AnyAsync(a => a.OrganizationId == organizationId && a.Code.ToLower() == lower && a.Id != exceptId, cancellationToken);
    }

    public async Task<bool> HasAnyNodeAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.AccountGroups.AnyAsync(g => g.OrganizationId == organizationId, cancellationToken)
        || await context.LedgerAccounts.AnyAsync(a => a.OrganizationId == organizationId, cancellationToken);

    public async Task<bool> HasActiveChildrenAsync(Guid groupId, CancellationToken cancellationToken) =>
        await context.AccountGroups.AnyAsync(g => g.ParentId == groupId && g.Active, cancellationToken)
        || await context.LedgerAccounts.AnyAsync(a => a.GroupId == groupId && a.Active, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListAccountIdsInSubtreeAsync(Guid organizationId, string groupPath, CancellationToken cancellationToken)
    {
        var groupIds = context.AccountGroups.Where(g => g.OrganizationId == organizationId && g.Path.StartsWith(groupPath)).Select(g => g.Id);
        return await context.LedgerAccounts.Where(a => groupIds.Contains(a.GroupId)).Select(a => a.Id).ToListAsync(cancellationToken);
    }

    public Task<IAsyncDisposable> LockChartAsync(Guid organizationId, CancellationToken cancellationToken) =>
        AdvisoryLock.AcquireAsync(context, $"acctcfg.coa:{organizationId}", cancellationToken);

    public void Add(AccountGroup group) => context.AccountGroups.Add(group);

    public void Add(LedgerAccount account) => context.LedgerAccounts.Add(account);

    public void ExpectVersion(object entity, uint rowVersion) => context.Entry(entity).Property("RowVersion").OriginalValue = rowVersion;

    public async Task<IReadOnlyList<ChartTemplate>> ListTemplatesAsync(CancellationToken cancellationToken) =>
        await context.ChartTemplates.AsNoTracking().Include(t => t.Lines).ToListAsync(cancellationToken);

    public Task<ChartTemplate?> GetActiveTemplateAsync(string code, CancellationToken cancellationToken)
    {
        var lower = code.Trim().ToLowerInvariant();
        return context.ChartTemplates.AsNoTracking().Include(t => t.Lines).FirstOrDefaultAsync(t => t.Active && t.Code.ToLower() == lower, cancellationToken);
    }

    public async Task<IReadOnlyList<ChartTemplate>> ListTemplateVersionsAsync(string code, CancellationToken cancellationToken)
    {
        var lower = code.Trim().ToLowerInvariant();
        return await context.ChartTemplates.Where(t => t.Code.ToLower() == lower).ToListAsync(cancellationToken);
    }

    public void Add(ChartTemplate template) => context.ChartTemplates.Add(template);

    public Task<CompanyChartProfile?> GetProfileAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.ChartProfiles.FirstOrDefaultAsync(p => p.OrganizationId == organizationId, cancellationToken);

    public void Add(CompanyChartProfile profile) => context.ChartProfiles.Add(profile);
}
