using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nexora.AccountingConfig.Domain.Calendar;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.AccountingConfig.Domain.Organizations;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Wolverine.EntityFrameworkCore;

namespace Nexora.AccountingConfig.Infrastructure.Persistence;

/// <summary>
/// Database of the Accounting Configuration service (<c>nexora_acct_config</c>, schema <c>acctcfg</c>): organisation
/// projection, Chart of Accounts (C2) and financial calendar (C3). Physical design: Phase2A_Database_Design.md §3.
/// </summary>
public sealed class AccountingConfigDbContext(DbContextOptions<AccountingConfigDbContext> options) : DbContext(options)
{
    public const string Schema = "acctcfg";
    public const string WolverineSchema = "wolverine";

    public DbSet<AccountingOrganization> Organizations => Set<AccountingOrganization>();

    public DbSet<AccountType> AccountTypes => Set<AccountType>();

    public DbSet<StatementClassification> StatementClassifications => Set<StatementClassification>();

    public DbSet<AccountGroup> AccountGroups => Set<AccountGroup>();

    public DbSet<LedgerAccount> LedgerAccounts => Set<LedgerAccount>();

    public DbSet<ChartTemplate> ChartTemplates => Set<ChartTemplate>();

    public DbSet<CompanyChartProfile> ChartProfiles => Set<CompanyChartProfile>();

    public DbSet<FinancialYear> FinancialYears => Set<FinancialYear>();

    public DbSet<FinancialPeriod> FinancialPeriods => Set<FinancialPeriod>();

    public DbSet<FinancialPeriodStatusChange> FinancialPeriodStatusChanges => Set<FinancialPeriodStatusChange>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AccountingConfigDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class AccountingConfigDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AccountingConfigDbContext>
{
    public AccountingConfigDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AccountingConfigDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_acct_config", typeof(AccountingConfigDbContext).Assembly.GetName().Name!);
        return new AccountingConfigDbContext(options.Options);
    }
}
