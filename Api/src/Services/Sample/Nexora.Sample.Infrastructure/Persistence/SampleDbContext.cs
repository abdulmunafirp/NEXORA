using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Sample.Domain.SampleItems;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Sample.Infrastructure.Persistence;

/// <summary>
/// Database of the Sample service (<c>nexora_sample</c>). No other service may access it. Scoped entities are filtered by
/// the request's data scope (DataAccessScopes.md §1.2–§1.3); writes outside it are refused at save.
/// </summary>
public sealed class SampleDbContext(DbContextOptions<SampleDbContext> options, IDataScope dataScope) : DbContext(options), IDataScopedDbContext
{
    public const string Schema = "sample";
    public const string WolverineSchema = "wolverine";

    public DbSet<SampleItem> SampleItems => Set<SampleItem>();

    public DataScopeFilterValues DataScopeFilter { get; } = new(dataScope);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SampleDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();

        // Maps the Wolverine inbox/outbox tables so outgoing messages are saved in the same transaction.
        // Wolverine creates and owns these tables itself (they are excluded from EF migrations).
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);

        // Last: every scoped entity gets the data-scope filter.
        modelBuilder.ApplyNexoraDataScopeFilters(this);
    }
}
