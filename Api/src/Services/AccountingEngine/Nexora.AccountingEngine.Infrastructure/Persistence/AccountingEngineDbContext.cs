using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Ledger;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Wolverine.EntityFrameworkCore;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>
/// Database of the Accounting Engine (<c>nexora_acct_engine</c>, schema <c>engine</c>; physical design:
/// Phase2A_Database_Design.md §4). The service connects as <see cref="RuntimeRole"/>; migrations run as the owner.
/// Journals are filtered by the request's data scope (company, branches, own records).
/// </summary>
public sealed class AccountingEngineDbContext(DbContextOptions<AccountingEngineDbContext> options, IDataScope dataScope) : DbContext(options), IDataScopedDbContext
{
    public const string Schema = "engine";
    public const string WolverineSchema = "wolverine";
    public const string RuntimeRole = "nexora_engine_app";
    public const string DraftNumberSequence = "journal_draft_number_seq";

    public DbSet<AccountingOrganization> Organizations => Set<AccountingOrganization>();

    public DbSet<Journal> Journals => Set<Journal>();

    /// <summary>Phase 3 C9: attachment counts per journal (Document service events).</summary>
    public DbSet<JournalAttachmentCount> JournalAttachmentCounts => Set<JournalAttachmentCount>();

    public DbSet<JournalStatusChange> JournalStatusChanges => Set<JournalStatusChange>();

    public DbSet<GlEntry> GlEntries => Set<GlEntry>();

    public DbSet<PostingRequest> PostingRequests => Set<PostingRequest>();

    public DbSet<AccountBalance> AccountBalances => Set<AccountBalance>();

    public DbSet<Party> Parties => Set<Party>();

    /// <summary>Party-master mode per company (Phase 4 C1).</summary>
    public DbSet<PartyMasterMode> PartyMasterModes => Set<PartyMasterMode>();

    public DbSet<OpenItem> OpenItems => Set<OpenItem>();

    public DbSet<Domain.Banking.BankAccount> BankAccounts => Set<Domain.Banking.BankAccount>();

    public DbSet<Allocation> Allocations => Set<Allocation>();

    public DbSet<VoucherAllocation> VoucherAllocations => Set<VoucherAllocation>();

    public DbSet<Domain.Banking.BankReconciliation> BankReconciliations => Set<Domain.Banking.BankReconciliation>();

    /// <summary>Reconciliation items for reads across reconciliations (cleared status of GL rows).</summary>
    public IQueryable<Domain.Banking.BankReconciliationItem> BankReconciliationItems => Set<Domain.Banking.BankReconciliationItem>();

    /// <summary>Journal lines for reads across journals (not a DbSet property, so the model and its FK names stay unchanged).</summary>
    public IQueryable<JournalLine> JournalLines => Set<JournalLine>();

    public DataScopeFilterValues DataScopeFilter { get; } = new(dataScope);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasSequence<long>(DraftNumberSequence);
        modelBuilder.ApplyNexoraAddressModel();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AccountingEngineDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);

        // Last: every scoped entity gets the data-scope filter.
        modelBuilder.ApplyNexoraDataScopeFilters(this);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class AccountingEngineDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AccountingEngineDbContext>
{
    public AccountingEngineDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AccountingEngineDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_acct_engine", typeof(AccountingEngineDbContext).Assembly.GetName().Name!);
        return new AccountingEngineDbContext(options.Options, new DataScopeState());
    }
}
