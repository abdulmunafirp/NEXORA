using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Domain.Banking;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.BuildingBlocks.Infrastructure.Persistence;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>Bank / cash accounts (Phase2B_Database_Design.md §3.8). <c>ux_bank_accounts_name_ci</c> is created in the migration (raw SQL).</summary>
internal sealed class BankAccountConfiguration : IEntityTypeConfiguration<BankAccount>
{
    public void Configure(EntityTypeBuilder<BankAccount> builder)
    {
        builder.ToTable("bank_accounts", t => t.HasCheckConstraint("ck_bank_accounts_kind", "kind IN ('Bank','Cash')"));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(a => a.Kind).HasMaxLength(10).IsRequired();
        builder.Property(a => a.Name).HasMaxLength(BankAccount.NameMaxLength).IsRequired();
        builder.Property(a => a.BankName).HasMaxLength(BankAccount.NameMaxLength);
        builder.Property(a => a.BranchName).HasMaxLength(BankAccount.NameMaxLength);
        builder.Property(a => a.AccountNumber).HasMaxLength(BankAccount.AccountNumberMaxLength);
        builder.Property(a => a.RoutingCode).HasMaxLength(BankAccount.RoutingCodeMaxLength);
        builder.Property(a => a.CurrencyCode).HasColumnType("char(3)").IsRequired();
        builder.Property(a => a.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(a => a.RowVersion).IsRowVersion();
        builder.HasIndex(a => new { a.OrganizationId, a.LedgerAccountId }).IsUnique().HasDatabaseName("ux_bank_accounts_ledger_account");
        builder.Property(a => a.CreatedAt).IsRequired();
        builder.Property(a => a.CreatedBy).HasMaxLength(100);
        builder.Property(a => a.ModifiedBy).HasMaxLength(100);
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BankAccountRepository(AccountingEngineDbContext context) : IBankAccountRepository
{
    public Task<BankAccount?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.BankAccounts.FirstOrDefaultAsync(a => a.OrganizationId == organizationId && a.Id == id, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, BankAccount>> GetManyAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? new Dictionary<Guid, BankAccount>()
            : await context.BankAccounts.AsNoTracking().Where(a => a.OrganizationId == organizationId && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, cancellationToken);

    public async Task<IReadOnlyList<BankAccount>> ListAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.BankAccounts.AsNoTracking().Where(a => a.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<bool> LedgerAccountTakenAsync(Guid organizationId, Guid ledgerAccountId, Guid? exceptId, CancellationToken cancellationToken) =>
        context.BankAccounts.AnyAsync(a => a.OrganizationId == organizationId && a.LedgerAccountId == ledgerAccountId && (exceptId == null || a.Id != exceptId), cancellationToken);

    public Task<bool> IsUsedAsync(Guid bankAccountId, CancellationToken cancellationToken) =>
        context.Journals.IgnoreDataScope().AnyAsync(j => j.BankAccountId == bankAccountId || j.CounterBankAccountId == bankAccountId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, decimal>> BookBalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> ledgerAccountIds, CancellationToken cancellationToken) =>
        ledgerAccountIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await context.AccountBalances.AsNoTracking()
                .Where(b => b.OrganizationId == organizationId && ledgerAccountIds.Contains(b.LedgerAccountId))
                .GroupBy(b => b.LedgerAccountId)
                .Select(g => new { Id = g.Key, Balance = g.Sum(b => b.DebitTotal - b.CreditTotal) })
                .ToDictionaryAsync(g => g.Id, g => g.Balance, cancellationToken);

    public Task<decimal> OpeningAsync(Guid organizationId, Guid ledgerAccountId, DateOnly before, CancellationToken cancellationToken) =>
        context.GlEntries.AsNoTracking().Where(e => e.OrganizationId == organizationId && e.LedgerAccountId == ledgerAccountId && e.PostingDate < before)
            .SumAsync(e => e.BaseDebit - e.BaseCredit, cancellationToken);

    public async Task<IReadOnlyList<BankTransactionRow>> TransactionsAsync(Guid organizationId, Guid ledgerAccountId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await context.GlEntries.AsNoTracking()
            .Where(e => e.OrganizationId == organizationId && e.LedgerAccountId == ledgerAccountId && e.PostingDate >= from && e.PostingDate <= to)
            .OrderBy(e => e.PostingDate).ThenBy(e => e.JournalNumber).ThenBy(e => e.LineNo)
            .Select(e => new BankTransactionRow(e.Id, e.PostingDate, e.JournalNumber, e.JournalType, e.JournalId, e.Description, e.BaseDebit, e.BaseCredit,
                context.BankReconciliationItems
                    .Where(i => i.GlEntryId == e.Id && context.BankReconciliations.Any(r => r.Id == i.ReconciliationId && r.Status == ReconciliationStatuses.Completed))
                    .Select(i => i.ClearedDate).FirstOrDefault()))
            .ToListAsync(cancellationToken);

    public void Add(BankAccount account) => context.BankAccounts.Add(account);

    public void ExpectVersion(BankAccount account, uint rowVersion) => context.Entry(account).Property(nameof(BankAccount.RowVersion)).OriginalValue = rowVersion;
}
