using Microsoft.EntityFrameworkCore;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Organizations;

namespace Nexora.AccountingConfig.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AccountingOrganizationRepository(AccountingConfigDbContext context) : IAccountingOrganizationRepository
{
    public Task<AccountingOrganization?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.Organizations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public void Add(AccountingOrganization organization) => context.Organizations.Add(organization);

    public async Task InsertIfMissingAsync(AccountingOrganization organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);

        // Parameterised (FormattableString); ON CONFLICT keeps a row an event or a parallel request inserted first.
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO acctcfg.organizations (id, parent_id, code, name, is_financial_entity, base_currency_code, path, active, last_event_at)
            VALUES ({organization.Id}, {organization.ParentId}, {organization.Code}, {organization.Name}, {organization.IsFinancialEntity},
                    {organization.BaseCurrencyCode}, {organization.Path}, {organization.Active}, {organization.LastEventAt})
            ON CONFLICT (id) DO NOTHING
            """,
            cancellationToken);
    }
}
