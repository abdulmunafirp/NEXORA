using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Infrastructure.Persistence;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>
/// The party-master mode, the migration export and the projection reads (Phase4_Database_Design.md §4.1–§4.2). Party ids
/// are unique across companies, and service callers have no data scope, so the reads here ignore it.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyMasterStore(AccountingEngineDbContext context) : IPartyMasterStore
{
    public async Task<IPartyMasterTransaction> BeginAsync(CancellationToken cancellationToken) =>
        context.Database.CurrentTransaction is null
            ? new EfPartyMasterTransaction(context, await context.Database.BeginTransactionAsync(cancellationToken))
            : new EfPartyMasterTransaction(context, null);

    public async Task<string> LockModeAsync(Guid organizationId, bool exclusive, CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO engine.party_master_modes (organization_id, mode, switched_at)
            SELECT {organizationId},
                   CASE WHEN has_parties THEN 'Engine' ELSE 'PartyService' END,
                   CASE WHEN has_parties THEN NULL ELSE now() END
              FROM (SELECT EXISTS (SELECT 1 FROM engine.parties WHERE organization_id = {organizationId}) AS has_parties) AS facts
            ON CONFLICT (organization_id) DO NOTHING
            """,
            cancellationToken);
        var query = exclusive
            ? context.Database.SqlQuery<string>($"SELECT mode AS \"Value\" FROM engine.party_master_modes WHERE organization_id = {organizationId} FOR UPDATE")
            : context.Database.SqlQuery<string>($"SELECT mode AS \"Value\" FROM engine.party_master_modes WHERE organization_id = {organizationId} FOR SHARE");
        var mode = (await query.ToListAsync(cancellationToken)).Single();

        // A row tracked before the lock may hold a stale mode.
        if (context.ChangeTracker.Entries<PartyMasterMode>().FirstOrDefault(e => e.Entity.OrganizationId == organizationId) is { } tracked)
        {
            await tracked.ReloadAsync(cancellationToken);
        }

        return mode;
    }

    public async Task<string> ModeAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.PartyMasterModes.AsNoTracking().Where(m => m.OrganizationId == organizationId).Select(m => m.Mode).FirstOrDefaultAsync(cancellationToken)
        ?? (await context.Parties.AnyAsync(p => p.OrganizationId == organizationId, cancellationToken) ? PartyMasterModes.Engine : PartyMasterModes.PartyService);

    public Task<PartyMasterMode?> GetAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.PartyMasterModes.FirstOrDefaultAsync(m => m.OrganizationId == organizationId, cancellationToken);

    public void Add(PartyMasterMode mode) => context.PartyMasterModes.Add(mode);

    public async Task<IReadOnlyList<MigrationCompanyFacts>> ListEngineCompaniesAsync(CancellationToken cancellationToken) =>
        (await context.Parties.AsNoTracking()
            .Where(p => !context.PartyMasterModes.Any(m => m.OrganizationId == p.OrganizationId && m.Mode == PartyMasterModes.PartyService))
            .GroupBy(p => p.OrganizationId)
            .Select(g => new { OrganizationId = g.Key, Count = g.Count() })
            .OrderBy(c => c.OrganizationId)
            .ToListAsync(cancellationToken))
        .Select(c => new MigrationCompanyFacts(c.OrganizationId, c.Count)).ToList();

    public async Task<IReadOnlyList<Party>> ExportPageAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken) =>
        await context.Parties.AsNoTracking().AsSplitQuery()
            .Include(p => p.Addresses).Include(p => p.ControlAccounts)
            .Where(p => p.OrganizationId == organizationId && (afterId == null || p.Id > afterId))
            .OrderBy(p => p.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public Task<Party?> GetForProjectionAsync(Guid partyId, CancellationToken cancellationToken) =>
        context.Parties.Include(p => p.ControlAccounts).FirstOrDefaultAsync(p => p.Id == partyId, cancellationToken);

    /// <summary>
    /// The sides come from the accounts the party's lines and open items use, matched to its current receivable / payable
    /// accounts. A use on an account no longer assigned counts for both sides, so a type change is never allowed by mistake.
    /// </summary>
    public async Task ResetToEngineForTestsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync($"SELECT set_config({PartyMasterHarness.Setting}, {PartyMasterHarness.Value}, true)", cancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO engine.party_master_modes (organization_id, mode, switched_at) VALUES ({organizationId}, 'Engine', NULL)
            ON CONFLICT (organization_id) DO UPDATE SET mode = 'Engine', switched_at = NULL
            """,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<PartyUsageFacts> UsageAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken)
    {
        var lineAccounts = await context.JournalLines.IgnoreDataScope().Where(l => l.PartyId == partyId).Select(l => l.LedgerAccountId).Distinct().ToListAsync(cancellationToken);
        var itemAccounts = await context.OpenItems.IgnoreDataScope().Where(i => i.OrganizationId == organizationId && i.PartyId == partyId).Select(i => i.LedgerAccountId).Distinct().ToListAsync(cancellationToken);
        var used = lineAccounts.Concat(itemAccounts).ToHashSet();
        if (used.Count == 0)
        {
            return new PartyUsageFacts(false, false, false);
        }

        var assigned = await context.Parties.AsNoTracking().Where(p => p.Id == partyId).SelectMany(p => p.ControlAccounts).Select(a => new { a.ControlKind, a.LedgerAccountId }).ToListAsync(cancellationToken);
        var receivable = assigned.Where(a => a.ControlKind == PartyControlKinds.Receivable).Select(a => a.LedgerAccountId).ToHashSet();
        var payable = assigned.Where(a => a.ControlKind == PartyControlKinds.Payable).Select(a => a.LedgerAccountId).ToHashSet();
        var unknown = used.Any(id => !receivable.Contains(id) && !payable.Contains(id));
        return new PartyUsageFacts(true, unknown || used.Overlaps(receivable), unknown || used.Overlaps(payable));
    }
}

/// <summary>Harness flag the guard <c>engine.guard_party_master_modes()</c> accepts for the Development-only reset.</summary>
internal static class PartyMasterHarness
{
    public const string Setting = "nexora.party_mode_reset";
    public const string Value = "harness";
}

/// <summary>The write / switch transaction; joins an outer transaction when one is open.</summary>
internal sealed class EfPartyMasterTransaction(AccountingEngineDbContext context, IDbContextTransaction? transaction) : IPartyMasterTransaction
{
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (transaction is not null && context.Database.CurrentTransaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public ValueTask DisposeAsync() => transaction?.DisposeAsync() ?? ValueTask.CompletedTask;
}
