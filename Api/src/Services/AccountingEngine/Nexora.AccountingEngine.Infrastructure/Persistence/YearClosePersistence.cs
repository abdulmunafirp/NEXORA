using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.AccountingEngine.Application.YearClose;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.AccountingEngine.Domain.YearClose;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>Processed year-end requests (Phase2B_Database_Design.md §3.11): append-only (trigger in the migration).</summary>
internal sealed class YearCloseRequestConfiguration : IEntityTypeConfiguration<YearCloseRequest>
{
    public void Configure(EntityTypeBuilder<YearCloseRequest> builder)
    {
        builder.ToTable("year_close_requests", t =>
        {
            t.HasCheckConstraint("ck_year_close_requests_kind", "kind IN ('Close','Reopen')");
            t.HasCheckConstraint("ck_year_close_requests_outcome", "outcome IN ('Posted','Failed')");
        });
        builder.HasKey(r => r.RequestId);
        builder.Property(r => r.RequestId).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Journal>().WithMany().HasForeignKey(r => r.JournalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.Kind).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Outcome).HasMaxLength(20).IsRequired();
        builder.Property(r => r.JournalNumber).HasMaxLength(50);
        builder.Property(r => r.NetResult).HasPrecision(19, 4);
        builder.Property(r => r.ReasonCode).HasMaxLength(60);
        builder.Property(r => r.Message).HasMaxLength(500);
        builder.HasIndex(r => new { r.OrganizationId, r.YearId });
    }
}

/// <summary>Opening snapshots: one current row per company, year, account and branch; no DELETE, UPDATE of superseded_at only (triggers).</summary>
internal sealed class YearOpeningBalanceConfiguration : IEntityTypeConfiguration<YearOpeningBalance>
{
    public void Configure(EntityTypeBuilder<YearOpeningBalance> builder)
    {
        builder.ToTable("year_opening_balances", t => t.HasCheckConstraint("ck_year_opening_balances_one_side", "debit >= 0 AND credit >= 0 AND (debit = 0 OR credit = 0)"));
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(b => b.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(b => b.Debit).HasPrecision(19, 4);
        builder.Property(b => b.Credit).HasPrecision(19, 4);
        builder.Property(b => b.CreatedBy).HasMaxLength(100).IsRequired();
        builder.Ignore(b => b.Net);
        builder.HasIndex(b => new { b.OrganizationId, b.YearId, b.LedgerAccountId, b.OrganizationUnitId }).IsUnique().HasFilter("superseded_at IS NULL").HasDatabaseName("ux_year_opening_balances_current");
        builder.HasIndex(b => new { b.OrganizationId, b.ClosedYearId });
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class YearCloseRepository(AccountingEngineDbContext context) : IYearCloseRepository
{
    public Task<YearCloseRequest?> GetRequestAsync(Guid requestId, CancellationToken cancellationToken) =>
        context.Set<YearCloseRequest>().AsNoTracking().FirstOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);

    public void Add(YearCloseRequest request) => context.Set<YearCloseRequest>().Add(request);

    public void Add(YearOpeningBalance balance) => context.Set<YearOpeningBalance>().Add(balance);

    public async Task<IReadOnlyList<AccountUnitBalance>> PeriodBalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> periodIds, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken) =>
        await Net(context.AccountBalances.AsNoTracking().Where(b => b.OrganizationId == organizationId && periodIds.Contains(b.PeriodId) && accountIds.Contains(b.LedgerAccountId)), cancellationToken);

    public async Task<IReadOnlyList<AccountUnitBalance>> CumulativeBalancesAsync(Guid organizationId, DateOnly asOf, CancellationToken cancellationToken) =>
        await Net(context.AccountBalances.AsNoTracking().Where(b => b.OrganizationId == organizationId && b.PeriodEndDate <= asOf), cancellationToken);

    public async Task<IReadOnlyList<YearOpeningBalance>> CurrentSnapshotAsync(Guid organizationId, Guid yearId, CancellationToken cancellationToken) =>
        await context.Set<YearOpeningBalance>().AsNoTracking().Where(b => b.OrganizationId == organizationId && b.YearId == yearId && b.SupersededAt == null).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<YearOpeningBalance>> SnapshotOfClosedYearAsync(Guid organizationId, Guid closedYearId, CancellationToken cancellationToken) =>
        await context.Set<YearOpeningBalance>().Where(b => b.OrganizationId == organizationId && b.ClosedYearId == closedYearId && b.SupersededAt == null).ToListAsync(cancellationToken);

    private static async Task<List<AccountUnitBalance>> Net(IQueryable<Domain.Ledger.AccountBalance> balances, CancellationToken cancellationToken) =>
        (await balances.GroupBy(b => new { b.LedgerAccountId, b.OrganizationUnitId })
            .Select(g => new { g.Key.LedgerAccountId, g.Key.OrganizationUnitId, Net = g.Sum(b => b.DebitTotal - b.CreditTotal) })
            .Where(x => x.Net != 0)
            .ToListAsync(cancellationToken))
        .Select(x => new AccountUnitBalance(x.LedgerAccountId, x.OrganizationUnitId, x.Net)).ToList();
}
