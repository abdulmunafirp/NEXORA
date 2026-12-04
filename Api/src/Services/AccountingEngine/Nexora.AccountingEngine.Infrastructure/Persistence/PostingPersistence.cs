using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Ledger;
using Nexora.AccountingEngine.Domain.Organizations;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>
/// GL rows (Phase2A_Database_Design.md §4.3): append-only by grants and triggers (migration <c>Posting</c>). Only
/// <c>created_at</c> / <c>created_by</c> (no modified columns: immutable).
/// </summary>
internal sealed class GlEntryConfiguration : IEntityTypeConfiguration<GlEntry>
{
    public void Configure(EntityTypeBuilder<GlEntry> builder)
    {
        builder.ToTable("gl_entries", t => t.HasCheckConstraint("ck_gl_entries_one_side",
            "base_debit >= 0 AND base_credit >= 0 AND debit >= 0 AND credit >= 0 AND (base_debit = 0) <> (base_credit = 0)"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.HasOne<Journal>().WithMany().HasForeignKey(e => e.JournalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalLine>().WithMany().HasForeignKey(e => e.JournalLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(e => e.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(e => e.JournalNumber).HasMaxLength(50).IsRequired();
        builder.Property(e => e.JournalType).HasMaxLength(30).IsRequired();
        foreach (var amount in new[] { nameof(GlEntry.Debit), nameof(GlEntry.Credit), nameof(GlEntry.BaseDebit), nameof(GlEntry.BaseCredit) })
        {
            builder.Property(amount).HasPrecision(19, 4);
        }

        builder.Property(e => e.CurrencyCode).HasColumnType("char(3)").IsRequired();
        builder.Property(e => e.ExchangeRate).HasPrecision(19, 8);
        builder.Property(e => e.Description).HasMaxLength(GlEntry.DescriptionMaxLength).IsRequired();
        builder.Property(e => e.SourceModule).HasMaxLength(50).IsRequired();
        builder.Property(e => e.SourceDocumentType).HasMaxLength(50);
        builder.Property(e => e.SourceDocumentId).HasMaxLength(100);
        builder.Property(e => e.CreatedBy).HasMaxLength(100).IsRequired();
        builder.HasIndex(e => e.JournalLineId).IsUnique().HasDatabaseName("ux_gl_entries_journal_line_id");
        builder.HasIndex(e => new { e.OrganizationId, e.LedgerAccountId, e.PostingDate, e.JournalNumber, e.LineNo }).HasDatabaseName("ix_gl_entries_ledger");
        builder.HasIndex(e => new { e.OrganizationId, e.PeriodId });
        builder.HasIndex(e => e.JournalId);
        builder.HasIndex(e => new { e.OrganizationId, e.OrganizationUnitId });
    }
}

/// <summary>
/// Balances: read-only mapping of the table the C8 migration created with SQL (excluded from migrations); written only by
/// the posting SQL in <see cref="EfPostingTransaction"/>.
/// </summary>
internal sealed class AccountBalanceConfiguration : IEntityTypeConfiguration<AccountBalance>
{
    public void Configure(EntityTypeBuilder<AccountBalance> builder)
    {
        builder.ToTable("account_balances", t => t.ExcludeFromMigrations());
        builder.HasKey(b => new { b.OrganizationId, b.LedgerAccountId, b.PeriodId, b.OrganizationUnitId });
        builder.Property(b => b.DebitTotal).HasPrecision(19, 4);
        builder.Property(b => b.CreditTotal).HasPrecision(19, 4);
    }
}

/// <summary>Stored posting results (append-only by trigger).</summary>
internal sealed class PostingRequestConfiguration : IEntityTypeConfiguration<PostingRequest>
{
    public void Configure(EntityTypeBuilder<PostingRequest> builder)
    {
        builder.ToTable("posting_requests", t => t.HasCheckConstraint("ck_posting_requests_action", "action IN ('post','reverse')"));
        builder.HasKey(r => new { r.JournalId, r.Action });
        builder.HasOne<Journal>().WithMany().HasForeignKey(r => r.JournalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.Action).HasMaxLength(20);
        builder.Property(r => r.IdempotencyKey).HasMaxLength(PostingRequest.KeyMaxLength);
        builder.Property(r => r.Result).HasColumnType("jsonb").IsRequired();
        builder.Property(r => r.CompletedBy).HasMaxLength(100).IsRequired();
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PostingStore(AccountingEngineDbContext context, OpenItemChangeFeed openItems) : IPostingStore
{
    public Task<PostingRequest?> FindRequestAsync(Guid journalId, string action, CancellationToken cancellationToken) =>
        context.PostingRequests.AsNoTracking().FirstOrDefaultAsync(r => r.JournalId == journalId && r.Action == action, cancellationToken);

    public async Task<IPostingTransaction> BeginAsync(CancellationToken cancellationToken) =>
        new EfPostingTransaction(context, await context.Database.BeginTransactionAsync(cancellationToken), openItems);

    public async Task<IReadOnlyList<GlEntry>> ListEntriesAsync(Guid organizationId, Guid journalId, CancellationToken cancellationToken) =>
        await context.GlEntries.AsNoTracking().Where(e => e.OrganizationId == organizationId && e.JournalId == journalId).OrderBy(e => e.LineNo).ToListAsync(cancellationToken);
}

/// <summary>
/// The posting transaction on the Engine context (design §4.3 SQL). Row locks and the sequence increment are released
/// at commit; disposing an uncommitted transaction rolls back everything, so no number is consumed.
/// </summary>
internal sealed class EfPostingTransaction(AccountingEngineDbContext context, IDbContextTransaction transaction, OpenItemChangeFeed openItems) : IPostingTransaction
{
    public async Task<bool> LockJournalAsync(Guid organizationId, Guid journalId, CancellationToken cancellationToken) =>
        (await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM engine.journals WHERE id = {journalId} AND organization_id = {organizationId} FOR UPDATE")
            .ToListAsync(cancellationToken)).Count == 1;

    public async Task<(long Value, string Format)> ReserveNumberAsync(Guid organizationId, string journalType, Guid yearId, string format, CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO engine.number_sequences (organization_id, journal_type, year_id, next_value, format_snapshot, updated_at)
            VALUES ({organizationId}, {journalType}, {yearId}, 1, {format}, now()) ON CONFLICT DO NOTHING
            """, cancellationToken);
        var value = (await context.Database.SqlQuery<long>(
            $"SELECT next_value AS \"Value\" FROM engine.number_sequences WHERE organization_id = {organizationId} AND journal_type = {journalType} AND year_id = {yearId} FOR UPDATE")
            .ToListAsync(cancellationToken)).Single();
        var snapshot = (await context.Database.SqlQuery<string>(
            $"SELECT format_snapshot AS \"Value\" FROM engine.number_sequences WHERE organization_id = {organizationId} AND journal_type = {journalType} AND year_id = {yearId}")
            .ToListAsync(cancellationToken)).Single();
        return (value, snapshot);
    }

    public Task ConsumeAsync(Guid organizationId, string journalType, Guid yearId, string number, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync(
            $"""
            UPDATE engine.number_sequences SET next_value = next_value + 1, last_number = {number}, updated_at = now()
            WHERE organization_id = {organizationId} AND journal_type = {journalType} AND year_id = {yearId}
            """, cancellationToken);

    public async Task AddEntriesAsync(IReadOnlyList<GlEntry> entries, DateOnly periodStart, DateOnly periodEnd, DateTimeOffset at, CancellationToken cancellationToken)
    {
        context.GlEntries.AddRange(entries);
        foreach (var total in entries.GroupBy(e => (e.OrganizationId, e.LedgerAccountId, e.PeriodId, e.OrganizationUnitId, e.YearId)))
        {
            var (organizationId, accountId, periodId, unitId, yearId) = total.Key;
            var debit = total.Sum(e => e.BaseDebit);
            var credit = total.Sum(e => e.BaseCredit);
            await context.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO engine.account_balances AS b (organization_id, ledger_account_id, period_id, organization_unit_id, year_id, period_start_date, period_end_date, debit_total, credit_total, last_posted_at)
                VALUES ({organizationId}, {accountId}, {periodId}, {unitId}, {yearId}, {periodStart}, {periodEnd}, {debit}, {credit}, {at})
                ON CONFLICT (organization_id, ledger_account_id, period_id, organization_unit_id)
                DO UPDATE SET debit_total = b.debit_total + EXCLUDED.debit_total, credit_total = b.credit_total + EXCLUDED.credit_total, last_posted_at = EXCLUDED.last_posted_at
                """, cancellationToken);
        }
    }

    public void Add(PostingRequest request) => context.PostingRequests.Add(request);

    /// <summary>Saves inside the open transaction; open-item changes being flushed are captured first so their events are not lost.</summary>
    public Task FlushAsync(CancellationToken cancellationToken)
    {
        openItems.Capture(context.ChangeTracker);
        return context.SaveChangesAsync(cancellationToken);
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (context.Database.CurrentTransaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}
