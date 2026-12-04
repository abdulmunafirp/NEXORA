using Microsoft.EntityFrameworkCore;
using Nexora.Workflow.Application.Organizations;
using Nexora.Workflow.Domain.Organizations;

namespace Nexora.Workflow.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class WorkflowOrganizationRepository(WorkflowDbContext context) : IWorkflowOrganizationRepository
{
    public Task<WorkflowOrganization?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.Organizations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public void Add(WorkflowOrganization organization) => context.Organizations.Add(organization);

    public async Task<IReadOnlyList<WorkflowOrganization>> ListAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await context.Organizations.AsNoTracking().Where(o => ids.Contains(o.Id)).ToListAsync(cancellationToken);

    public async Task InsertIfMissingAsync(WorkflowOrganization organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);

        // Parameterised (FormattableString); ON CONFLICT keeps a row an event or a parallel request inserted first.
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO workflow.organizations (id, parent_id, code, name, is_financial_entity, base_currency_code, path, active, last_event_at)
            VALUES ({organization.Id}, {organization.ParentId}, {organization.Code}, {organization.Name}, {organization.IsFinancialEntity},
                    {organization.BaseCurrencyCode}, {organization.Path}, {organization.Active}, {organization.LastEventAt})
            ON CONFLICT (id) DO NOTHING
            """,
            cancellationToken);
    }
}
