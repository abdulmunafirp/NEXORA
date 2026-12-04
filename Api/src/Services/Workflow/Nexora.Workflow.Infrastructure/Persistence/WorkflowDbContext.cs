using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Workflow.Domain.Approvals;
using Nexora.Workflow.Domain.Organizations;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Workflow.Infrastructure.Persistence;

/// <summary>
/// Database of the Workflow service (<c>nexora_workflow</c>, schema <c>workflow</c>; physical design:
/// Phase2A_Database_Design.md §5). Rules are filtered by company, instances by company and branch (data scope).
/// </summary>
public sealed class WorkflowDbContext(DbContextOptions<WorkflowDbContext> options, IDataScope dataScope) : DbContext(options), IDataScopedDbContext
{
    public const string Schema = "workflow";
    public const string WolverineSchema = "wolverine";

    public DbSet<WorkflowOrganization> Organizations => Set<WorkflowOrganization>();

    public DbSet<ApprovalRule> ApprovalRules => Set<ApprovalRule>();

    public DbSet<ApprovalInstance> ApprovalInstances => Set<ApprovalInstance>();

    public DbSet<ApprovalStep> ApprovalSteps => Set<ApprovalStep>();

    public DataScopeFilterValues DataScopeFilter { get; } = new(dataScope);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(WorkflowDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);

        // Last: every scoped entity gets the data-scope filter.
        modelBuilder.ApplyNexoraDataScopeFilters(this);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class WorkflowDbContextDesignTimeFactory : IDesignTimeDbContextFactory<WorkflowDbContext>
{
    public WorkflowDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<WorkflowDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_workflow", typeof(WorkflowDbContext).Assembly.GetName().Name!);
        return new WorkflowDbContext(options.Options, new DataScopeState());
    }
}
