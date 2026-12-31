using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Ledger;
using Nexora.Reporting.Domain.Reference;
using Nexora.Reporting.Domain.Runs;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <summary>
/// The reporting store (<c>nexora_reporting</c>, schema <c>reporting</c>, D5): a rebuildable read model filled from events
/// and the accounting services' gRPC feeds – never from their databases. Physical design: Phase3_Database_Design.md §2.
/// The ledger tables (C2) are branch-scoped: the Phase 1 data-scope filter applies to every query.
/// </summary>
public sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options, IDataScope dataScope) : DbContext(options), IDataScopedDbContext
{
    public const string Schema = "reporting";
    public const string WolverineSchema = "wolverine";

    public DbSet<ReportingCompany> Companies => Set<ReportingCompany>();

    public DbSet<ReportingOrganization> Organizations => Set<ReportingOrganization>();

    public DbSet<StatementClassification> StatementClassifications => Set<StatementClassification>();

    public DbSet<ReportingAccountGroup> AccountGroups => Set<ReportingAccountGroup>();

    public DbSet<ReportingAccount> Accounts => Set<ReportingAccount>();

    public DbSet<ReportingYear> FinancialYears => Set<ReportingYear>();

    public DbSet<ReportingPeriod> FinancialPeriods => Set<ReportingPeriod>();

    public DbSet<ReportingParty> Parties => Set<ReportingParty>();

    public DbSet<LedgerLine> LedgerLines => Set<LedgerLine>();

    public DbSet<PeriodBalance> PeriodBalances => Set<PeriodBalance>();

    public DbSet<ProjectedOpenItem> OpenItems => Set<ProjectedOpenItem>();

    public DbSet<ProjectedAllocation> Allocations => Set<ProjectedAllocation>();

    public DbSet<RebuildRun> RebuildRuns => Set<RebuildRun>();

    public DbSet<ReconciliationRun> ReconciliationRuns => Set<ReconciliationRun>();

    public DbSet<ReconciliationDifference> ReconciliationDifferences => Set<ReconciliationDifference>();

    /// <summary>C11b operational reconciliation (Phase4_Database_Design.md §25).</summary>
    public DbSet<OperationalReconciliationRun> OperationalRuns => Set<OperationalReconciliationRun>();

    public DbSet<OperationalReconciliationDifference> OperationalDifferences => Set<OperationalReconciliationDifference>();

    /// <summary>C3 statement layouts (standard templates and company copies).</summary>
    public DbSet<Domain.Layouts.StatementLayout> StatementLayouts => Set<Domain.Layouts.StatementLayout>();

    public DataScopeFilterValues DataScopeFilter { get; } = new(dataScope);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReportingDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);

        // Last: every scoped entity (ledger lines, period balances, open items) gets the data-scope filter.
        modelBuilder.ApplyNexoraDataScopeFilters(this);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class ReportingDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ReportingDbContext>
{
    public ReportingDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ReportingDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_reporting", typeof(ReportingDbContext).Assembly.GetName().Name!);
        return new ReportingDbContext(options.Options, new DataScopeState());
    }
}
