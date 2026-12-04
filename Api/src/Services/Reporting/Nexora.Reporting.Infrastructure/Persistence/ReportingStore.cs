using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Reference;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReportingStore(ReportingDbContext context) : IReportingStore
{
    public Task<ReportingCompany?> GetCompanyAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.Companies.FirstOrDefaultAsync(c => c.OrganizationId == organizationId, cancellationToken);

    public async Task<ReportingCompany> TrackCompanyAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (context.Companies.Local.FirstOrDefault(c => c.OrganizationId == organizationId) is { } tracked)
        {
            return tracked;
        }

        if (await GetCompanyAsync(organizationId, cancellationToken) is { } known)
        {
            return known;
        }

        // Parameterised (FormattableString); ON CONFLICT keeps a row a parallel consumer or request inserted first.
        await context.Database.ExecuteSqlAsync(
            $"INSERT INTO reporting.reporting_companies (organization_id, status, reconciliation_status) VALUES ({organizationId}, {CompanyStatuses.NotLoaded}, {ReconciliationStatuses.NotRun}) ON CONFLICT (organization_id) DO NOTHING",
            cancellationToken);
        return await GetCompanyAsync(organizationId, cancellationToken)
            ?? throw new InvalidOperationException($"Reporting company {organizationId} could not be registered.");
    }

    public async Task<IReadOnlyList<ReportingCompany>> ListCompaniesAsync(CancellationToken cancellationToken) =>
        await context.Companies.AsNoTracking().OrderBy(c => c.OrganizationId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListCompaniesNeedingSyncAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await context.Companies.AsNoTracking()
            .Where(c => (c.Status == CompanyStatuses.NotLoaded || c.Status == CompanyStatuses.Loading
                         || c.ChartSyncRequestedAt != null || c.CalendarSyncRequestedAt != null || c.PartySyncRequestedAt != null
                         || c.OrganizationSyncRequestedAt != null)
                        && (c.NextAttemptAt == null || c.NextAttemptAt <= now))
            .OrderBy(c => c.OrganizationId)
            .Select(c => c.OrganizationId)
            .ToListAsync(cancellationToken);

    public async Task<(IReportingTransaction Transaction, ReportingCompany Company)?> TryLockCompanyAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var locked = await context.Database
                .SqlQuery<Guid>($"SELECT organization_id AS \"Value\" FROM reporting.reporting_companies WHERE organization_id = {organizationId} FOR UPDATE SKIP LOCKED")
                .ToListAsync(cancellationToken);
            if (locked.Count == 0)
            {
                await transaction.DisposeAsync();
                return null;
            }

            var company = await context.Companies.FirstAsync(c => c.OrganizationId == organizationId, cancellationToken);
            return (new EfReportingTransaction(context, transaction), company);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<ICompanyLockScope> LockCompanyForEventAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await context.Database.ExecuteSqlAsync(
                $"INSERT INTO reporting.reporting_companies (organization_id, status, reconciliation_status) VALUES ({organizationId}, {CompanyStatuses.NotLoaded}, {ReconciliationStatuses.NotRun}) ON CONFLICT (organization_id) DO NOTHING",
                cancellationToken);
            await context.Database
                .SqlQuery<Guid>($"SELECT organization_id AS \"Value\" FROM reporting.reporting_companies WHERE organization_id = {organizationId} FOR UPDATE")
                .ToListAsync(cancellationToken);

            // Track the locked row with its current state (a row tracked earlier in this scope is refreshed).
            if (context.Companies.Local.FirstOrDefault(c => c.OrganizationId == organizationId) is { } tracked)
            {
                await context.Entry(tracked).ReloadAsync(cancellationToken);
            }
            else
            {
                await context.Companies.FirstAsync(c => c.OrganizationId == organizationId, cancellationToken);
            }

            return new EfCompanyLockScope(context, transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<Guid?> FindCompanyOfUnitAsync(Guid unitId, CancellationToken cancellationToken)
    {
        // Walk up by parent id (always carried by the events); the stored path can be missing while an ancestor is unknown.
        Guid? current = unitId;
        var seen = new HashSet<Guid>();
        while (current is { } id && seen.Add(id) && seen.Count <= 64)
        {
            var unit = await context.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
            if (unit is null)
            {
                return null;
            }

            if (unit.IsFinancialEntity && await context.Companies.AsNoTracking().AnyAsync(c => c.OrganizationId == id, cancellationToken))
            {
                return id;
            }

            current = unit.ParentId;
        }

        return null;
    }

    public async Task<IReadOnlyList<ReportingOrganization>> ListOrganizationsUnderAsync(string pathPrefix, CancellationToken cancellationToken) =>
        await context.Organizations.Where(o => o.Path != null && o.Path.StartsWith(pathPrefix)).ToListAsync(cancellationToken);

    public Task<ReportingOrganization?> GetOrganizationAsync(Guid id, CancellationToken cancellationToken) =>
        context.Organizations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public void Add(ReportingOrganization organization) => context.Organizations.Add(organization);

    public async Task InsertIfMissingAsync(ReportingOrganization organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO reporting.organizations (id, parent_id, type_code, code, name, is_financial_entity, base_currency_code, path, active, last_event_at)
            VALUES ({organization.Id}, {organization.ParentId}, {organization.TypeCode}, {organization.Code}, {organization.Name}, {organization.IsFinancialEntity},
                    {organization.BaseCurrencyCode}, {organization.Path}, {organization.Active}, {organization.LastEventAt})
            ON CONFLICT (id) DO NOTHING
            """,
            cancellationToken);
    }

    public async Task<IReadOnlyList<StatementClassification>> ListClassificationsAsync(CancellationToken cancellationToken) =>
        await context.StatementClassifications.ToListAsync(cancellationToken);

    public void Add(StatementClassification classification) => context.StatementClassifications.Add(classification);

    public Task<ReportingAccountGroup?> GetGroupAsync(Guid id, CancellationToken cancellationToken) =>
        context.AccountGroups.FirstOrDefaultAsync(g => g.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ReportingAccountGroup>> ListGroupsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.AccountGroups.Where(g => g.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public void Add(ReportingAccountGroup group) => context.AccountGroups.Add(group);

    public Task<ReportingAccount?> GetAccountAsync(Guid id, CancellationToken cancellationToken) =>
        context.Accounts.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ReportingAccount>> ListAccountsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Accounts.Where(a => a.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public void Add(ReportingAccount account) => context.Accounts.Add(account);

    public Task<int> CountKnownAccountsAsync(IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken) =>
        context.Accounts.CountAsync(a => accountIds.Contains(a.Id), cancellationToken);

    public Task<ReportingYear?> GetYearAsync(Guid id, CancellationToken cancellationToken) =>
        context.FinancialYears.FirstOrDefaultAsync(y => y.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ReportingYear>> ListYearsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.FinancialYears.Where(y => y.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public void Add(ReportingYear year) => context.FinancialYears.Add(year);

    public Task<ReportingPeriod?> GetPeriodAsync(Guid id, CancellationToken cancellationToken) =>
        context.FinancialPeriods.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ReportingPeriod>> ListPeriodsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.FinancialPeriods.Where(p => p.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public void Add(ReportingPeriod period) => context.FinancialPeriods.Add(period);

    public Task<ReportingParty?> GetPartyAsync(Guid id, CancellationToken cancellationToken) =>
        context.Parties.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ReportingParty>> ListPartiesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Parties.Where(p => p.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public void Add(ReportingParty party) => context.Parties.Add(party);

    public async Task<ReferenceCounts> CountAsync(Guid organizationId, CancellationToken cancellationToken) => new(
        await context.AccountGroups.CountAsync(g => g.OrganizationId == organizationId, cancellationToken),
        await context.Accounts.CountAsync(a => a.OrganizationId == organizationId, cancellationToken),
        await context.FinancialYears.CountAsync(y => y.OrganizationId == organizationId, cancellationToken),
        await context.FinancialPeriods.CountAsync(p => p.OrganizationId == organizationId, cancellationToken),
        await context.Parties.CountAsync(p => p.OrganizationId == organizationId, cancellationToken));
}

/// <summary>The sync worker's transaction: holds the company row lock until it commits or is disposed (rollback).</summary>
internal sealed class EfReportingTransaction(ReportingDbContext context, IDbContextTransaction transaction) : IReportingTransaction
{
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}

/// <summary>
/// A reference event's transaction holding the company row lock (X13 Plan 2). The outbox unit of work commits the open
/// transaction when it flushes (C2 lesson), so this commits only if the transaction is still open.
/// </summary>
internal sealed class EfCompanyLockScope(ReportingDbContext context, IDbContextTransaction transaction) : ICompanyLockScope
{
    public async Task CompleteAsync(CancellationToken cancellationToken)
    {
        if (context.Database.CurrentTransaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}
