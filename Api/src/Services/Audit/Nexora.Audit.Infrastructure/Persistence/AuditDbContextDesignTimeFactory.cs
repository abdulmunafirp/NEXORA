using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nexora.BuildingBlocks.Infrastructure;

namespace Nexora.Audit.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c> to generate migrations. It never connects, so it holds no credentials.</summary>
internal sealed class AuditDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AuditDbContext>
{
    private const string DesignTimeConnectionString = "Host=localhost;Database=nexora_audit";

    public AuditDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AuditDbContext>();
        options.UseNexoraPostgres(DesignTimeConnectionString, typeof(AuditDbContext).Assembly.GetName().Name!);
        return new AuditDbContext(options.Options);
    }
}
