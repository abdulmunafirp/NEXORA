using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Domain.Banking;
using Nexora.AccountingEngine.Domain.Ledger;
using Nexora.AccountingEngine.Domain.Organizations;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>Bank reconciliations (Phase2B_Database_Design.md §3.9). The guard triggers are created in the migration (raw SQL).</summary>
internal sealed class BankReconciliationConfiguration : IEntityTypeConfiguration<BankReconciliation>
{
    public void Configure(EntityTypeBuilder<BankReconciliation> builder)
    {
        builder.ToTable("bank_reconciliations", t =>
        {
            t.HasCheckConstraint("ck_bank_reconciliations_status", "status IN ('Draft','Completed')");
            t.HasCheckConstraint("ck_bank_reconciliations_completed", "(status = 'Completed') = (completed_at IS NOT NULL)");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BankAccount>().WithMany().HasForeignKey(r => r.BankAccountId).OnDelete(DeleteBehavior.Restrict);
        foreach (var amount in new[] { nameof(BankReconciliation.StatementBalance), nameof(BankReconciliation.BookBalance), nameof(BankReconciliation.UnclearedTotal) })
        {
            builder.Property(amount).HasPrecision(19, 4);
        }

        builder.Property(r => r.Status).HasMaxLength(20).IsRequired().HasDefaultValue(ReconciliationStatuses.Draft).HasSentinel(ReconciliationStatuses.Draft);
        builder.Property(r => r.CompletedBy).HasMaxLength(100);
        builder.Property(r => r.RowVersion).IsRowVersion();
        builder.HasMany(r => r.Items).WithOne().HasForeignKey(i => i.ReconciliationId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(r => r.BankAccountId).IsUnique().HasFilter("status = 'Draft'").HasDatabaseName("ux_bank_reconciliations_one_draft");
        builder.HasIndex(r => new { r.BankAccountId, r.StatementDate }).HasDatabaseName("ix_bank_reconciliations_bank_account_id_statement_date");
        builder.HasIndex(r => r.OrganizationId);
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.CreatedBy).HasMaxLength(100);
        builder.Property(r => r.ModifiedBy).HasMaxLength(100);
    }
}

/// <summary>Reconciliation items: a GL row is cleared once (<c>ux_bank_reconciliation_items_gl_entry</c>).</summary>
internal sealed class BankReconciliationItemConfiguration : IEntityTypeConfiguration<BankReconciliationItem>
{
    public void Configure(EntityTypeBuilder<BankReconciliationItem> builder)
    {
        builder.ToTable("bank_reconciliation_items", t => t.HasCheckConstraint("ck_bank_reconciliation_items_kind",
            "(item_kind = 'Cleared' AND gl_entry_id IS NOT NULL AND cleared_date IS NOT NULL AND amount IS NULL) OR " +
            "(item_kind = 'StatementLine' AND gl_entry_id IS NULL AND statement_date IS NOT NULL AND description IS NOT NULL AND amount IS NOT NULL)"));
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.ItemKind).HasMaxLength(20).IsRequired();
        builder.HasOne<GlEntry>().WithMany().HasForeignKey(i => i.GlEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(i => i.Description).HasMaxLength(BankReconciliation.DescriptionMaxLength);
        builder.Property(i => i.Amount).HasPrecision(19, 4);
        builder.HasIndex(i => i.GlEntryId).IsUnique().HasFilter("gl_entry_id IS NOT NULL").HasDatabaseName("ux_bank_reconciliation_items_gl_entry");
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BankReconciliationRepository(AccountingEngineDbContext context) : IBankReconciliationRepository
{
    public Task<BankReconciliation?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.BankReconciliations.Include(r => r.Items).FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<BankReconciliation>> ListAsync(Guid organizationId, Guid bankAccountId, CancellationToken cancellationToken) =>
        await context.BankReconciliations.AsNoTracking().Where(r => r.OrganizationId == organizationId && r.BankAccountId == bankAccountId).ToListAsync(cancellationToken);

    public Task<bool> DraftExistsAsync(Guid bankAccountId, CancellationToken cancellationToken) =>
        context.BankReconciliations.AnyAsync(r => r.BankAccountId == bankAccountId && r.Status == ReconciliationStatuses.Draft, cancellationToken);

    public Task<BankReconciliation?> LatestCompletedAsync(Guid bankAccountId, CancellationToken cancellationToken) =>
        context.BankReconciliations.AsNoTracking().Where(r => r.BankAccountId == bankAccountId && r.Status == ReconciliationStatuses.Completed)
            .OrderByDescending(r => r.StatementDate).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<ReconciliationRow>> CandidateRowsAsync(Guid organizationId, Guid ledgerAccountId, DateOnly statementDate, Guid reconciliationId, CancellationToken cancellationToken) =>
        await context.GlEntries.AsNoTracking()
            .Where(e => e.OrganizationId == organizationId && e.LedgerAccountId == ledgerAccountId && e.PostingDate <= statementDate)
            .Where(e => !context.BankReconciliationItems.Any(i => i.GlEntryId == e.Id && i.ReconciliationId != reconciliationId))
            .OrderBy(e => e.PostingDate).ThenBy(e => e.JournalNumber).ThenBy(e => e.LineNo)
            .Select(e => new ReconciliationRow(e.Id, e.PostingDate, e.JournalNumber, e.JournalType, e.JournalId, e.Description, e.BaseDebit, e.BaseCredit))
            .ToListAsync(cancellationToken);

    public Task<decimal> BookBalanceAsync(Guid organizationId, Guid ledgerAccountId, DateOnly asOf, CancellationToken cancellationToken) =>
        context.GlEntries.AsNoTracking().Where(e => e.OrganizationId == organizationId && e.LedgerAccountId == ledgerAccountId && e.PostingDate <= asOf)
            .SumAsync(e => e.BaseDebit - e.BaseCredit, cancellationToken);

    public void Add(BankReconciliation reconciliation) => context.BankReconciliations.Add(reconciliation);

    public void Remove(BankReconciliation reconciliation) => context.BankReconciliations.Remove(reconciliation);

    public void ExpectVersion(BankReconciliation reconciliation, uint rowVersion) =>
        context.Entry(reconciliation).Property(nameof(BankReconciliation.RowVersion)).OriginalValue = rowVersion;

    public void MarkChanged(BankReconciliation reconciliation) =>
        context.Entry(reconciliation).Property(nameof(BankReconciliation.StatementBalance)).IsModified = true;
}
