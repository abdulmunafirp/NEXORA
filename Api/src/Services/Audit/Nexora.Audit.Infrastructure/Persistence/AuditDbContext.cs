using Microsoft.EntityFrameworkCore;
using Nexora.Audit.Domain.AuditRecords;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Audit.Infrastructure.Persistence;

/// <summary>
/// Database of the Audit service (<c>nexora_audit</c>). No other service may access it.
/// The runtime login (<c>nexora_audit_app</c>) may only SELECT and INSERT audit tables; migrations run as the owner.
/// </summary>
public sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public const string Schema = "audit";
    public const string WolverineSchema = "wolverine";

    /// <summary>Runtime database role (created by setup-postgres.ps1 / deploy/postgres; granted rights by the migration).</summary>
    public const string RuntimeRole = "nexora_audit_app";

    public DbSet<AuditRecord> AuditRecords => Set<AuditRecord>();

    public DbSet<AuditChainCheckpoint> ChainCheckpoints => Set<AuditChainCheckpoint>();

    public DbSet<AuditUser> UserDirectory => Set<AuditUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AuditDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);
    }
}
