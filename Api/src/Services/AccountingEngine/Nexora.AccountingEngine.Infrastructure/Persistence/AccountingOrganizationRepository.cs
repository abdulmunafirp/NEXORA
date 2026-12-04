using Microsoft.EntityFrameworkCore;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Domain.Organizations;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AccountingOrganizationRepository(AccountingEngineDbContext context) : IAccountingOrganizationRepository
{
    public Task<AccountingOrganization?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.Organizations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public void Add(AccountingOrganization organization) => context.Organizations.Add(organization);

    public async Task<IReadOnlyList<AccountingOrganization>> ListAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await context.Organizations.AsNoTracking().Where(o => ids.Contains(o.Id)).ToListAsync(cancellationToken);

    public async Task InsertIfMissingAsync(AccountingOrganization organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);

        // Parameterised (FormattableString); ON CONFLICT keeps a row an event or a parallel request inserted first.
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO engine.organizations (id, parent_id, code, name, is_financial_entity, base_currency_code, path, active, last_event_at)
            VALUES ({organization.Id}, {organization.ParentId}, {organization.Code}, {organization.Name}, {organization.IsFinancialEntity},
                    {organization.BaseCurrencyCode}, {organization.Path}, {organization.Active}, {organization.LastEventAt})
            ON CONFLICT (id) DO NOTHING
            """,
            cancellationToken);
    }
}
