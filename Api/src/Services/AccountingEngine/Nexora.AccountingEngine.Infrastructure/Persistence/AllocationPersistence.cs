using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.AccountingEngine.Domain.Parties;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>Allocations (Phase2B_Database_Design.md, ReceivablesPayables.md §1.4). The guard trigger is created in the migration (raw SQL).</summary>
internal sealed class AllocationConfiguration : IEntityTypeConfiguration<Allocation>
{
    public void Configure(EntityTypeBuilder<Allocation> builder)
    {
        builder.ToTable("allocations", t =>
        {
            t.HasCheckConstraint("ck_allocations_amount", "amount > 0");
            t.HasCheckConstraint("ck_allocations_source", "source IN ('Manual','Voucher') AND (source = 'Voucher') = (journal_id IS NOT NULL)");
            t.HasCheckConstraint("ck_allocations_items", "debit_open_item_id <> credit_open_item_id");
            t.HasCheckConstraint("ck_allocations_reversed", "(reversed_at IS NULL) = (reverse_reason IS NULL)");
        });
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Party>().WithMany().HasForeignKey(a => a.PartyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OpenItem>().WithMany().HasForeignKey(a => a.DebitOpenItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OpenItem>().WithMany().HasForeignKey(a => a.CreditOpenItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Journal>().WithMany().HasForeignKey(a => a.JournalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(a => a.Amount).HasPrecision(19, 4);
        builder.Property(a => a.Source).HasMaxLength(20).IsRequired();
        builder.Property(a => a.ReversedBy).HasMaxLength(100);
        builder.Property(a => a.ReverseReason).HasMaxLength(Allocation.ReasonMaxLength);
        builder.HasIndex(a => new { a.OrganizationId, a.PartyId });
        builder.HasIndex(a => a.DebitOpenItemId);
        builder.HasIndex(a => a.CreditOpenItemId);
        builder.HasIndex(a => a.JournalId);
        builder.Property(a => a.CreatedAt).IsRequired();
        builder.Property(a => a.CreatedBy).HasMaxLength(100);
        builder.Property(a => a.ModifiedBy).HasMaxLength(100);
    }
}

/// <summary>Allocation proposals of draft vouchers (one per voucher and open item).</summary>
internal sealed class VoucherAllocationConfiguration : IEntityTypeConfiguration<VoucherAllocation>
{
    public void Configure(EntityTypeBuilder<VoucherAllocation> builder)
    {
        builder.ToTable("voucher_allocations", t => t.HasCheckConstraint("ck_voucher_allocations_amount", "amount > 0"));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasOne<Journal>().WithMany().HasForeignKey(a => a.JournalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OpenItem>().WithMany().HasForeignKey(a => a.OpenItemId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(a => a.Amount).HasPrecision(19, 4);
        builder.HasIndex(a => new { a.JournalId, a.OpenItemId }).IsUnique().HasDatabaseName("ux_voucher_allocations_journal_item");
        builder.HasIndex(a => a.OpenItemId);
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AllocationRepository(AccountingEngineDbContext context) : IAllocationRepository
{
    private static readonly string[] OpenStatuses = [OpenItemStatuses.Open, OpenItemStatuses.PartlyAllocated];

    public async Task<IAllocationTransaction> BeginAsync(CancellationToken cancellationToken) =>
        context.Database.CurrentTransaction is null ? new EfAllocationTransaction(context, await context.Database.BeginTransactionAsync(cancellationToken)) : new EfAllocationTransaction(context, null);

    public async Task<IReadOnlyList<Guid>> LockOpenItemsAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var list = ids.Distinct().ToArray();
        return list.Length == 0
            ? []
            : await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM engine.open_items WHERE organization_id = {organizationId} AND id = ANY({list}) ORDER BY id FOR UPDATE").ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OpenItem>> GetOpenItemsAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var trackedBefore = context.ChangeTracker.Entries<OpenItem>().Where(e => e.State == EntityState.Unchanged).Select(e => e.Entity.Id).ToHashSet();
        var items = await context.OpenItems.Where(i => i.OrganizationId == organizationId && ids.Contains(i.Id)).ToListAsync(cancellationToken);
        foreach (var item in items.Where(i => trackedBefore.Contains(i.Id)))
        {
            await context.Entry(item).ReloadAsync(cancellationToken); // an instance tracked before the lock may hold stale open amounts
        }

        return items;
    }

    public async Task<IReadOnlyList<OpenItem>> OpenItemsOnSideAsync(Guid organizationId, Guid partyId, Guid? ledgerAccountId, string side, CancellationToken cancellationToken) =>
        await context.OpenItems.AsNoTracking()
            .Where(i => i.OrganizationId == organizationId && i.PartyId == partyId && i.Side == side && OpenStatuses.Contains(i.Status) && (ledgerAccountId == null || i.LedgerAccountId == ledgerAccountId))
            .OrderBy(i => i.DueDate).ThenBy(i => i.DocumentDate).ThenBy(i => i.JournalNumber)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> OpenItemIdsByRefAsync(Guid organizationId, Guid partyId, Guid ledgerAccountId, string side, string documentRef, CancellationToken cancellationToken) =>
        await context.OpenItems.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.OrganizationId == organizationId && i.PartyId == partyId && i.LedgerAccountId == ledgerAccountId && i.Side == side && OpenStatuses.Contains(i.Status) && i.DocumentRef == documentRef)
            .OrderBy(i => i.DueDate).ThenBy(i => i.DocumentDate).ThenBy(i => i.JournalNumber)
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);

    public Task<Allocation?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Allocations.FirstOrDefaultAsync(a => a.OrganizationId == organizationId && a.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Allocation>> ListAsync(Guid organizationId, Guid? partyId, Guid? openItemId, CancellationToken cancellationToken) =>
        await context.Allocations.AsNoTracking()
            .Where(a => a.OrganizationId == organizationId && (partyId == null || a.PartyId == partyId) && (openItemId == null || a.DebitOpenItemId == openItemId || a.CreditOpenItemId == openItemId))
            .ToListAsync(cancellationToken);

    public void Add(Allocation allocation) => context.Allocations.Add(allocation);

    public async Task<IReadOnlyList<VoucherAllocation>> ProposalsAsync(Guid journalId, CancellationToken cancellationToken) =>
        await context.VoucherAllocations.Where(a => a.JournalId == journalId).OrderBy(a => a.Id).ToListAsync(cancellationToken);

    public async Task ReplaceProposalsAsync(Guid journalId, IReadOnlyList<VoucherAllocation> proposals, CancellationToken cancellationToken)
    {
        context.VoucherAllocations.RemoveRange(await context.VoucherAllocations.Where(a => a.JournalId == journalId).ToListAsync(cancellationToken));
        context.VoucherAllocations.AddRange(proposals);
    }
}

/// <summary>The allocation transaction; joins an outer transaction (posting) when one is open.</summary>
internal sealed class EfAllocationTransaction(AccountingEngineDbContext context, IDbContextTransaction? transaction) : IAllocationTransaction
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
