using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Configuration.Domain.Settings;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Configuration.Infrastructure.Persistence;

/// <summary>
/// Database of the Configuration service (<c>nexora_config</c>, schema <c>config</c>). Business settings only; never
/// secrets, connection strings or infrastructure configuration (ConfigurationSettings.md).
/// </summary>
public sealed class ConfigurationDbContext(DbContextOptions<ConfigurationDbContext> options) : DbContext(options)
{
    public const string Schema = "config";
    public const string WolverineSchema = "wolverine";

    public DbSet<SettingDefinition> SettingDefinitions => Set<SettingDefinition>();

    public DbSet<SettingValue> SettingValues => Set<SettingValue>();

    public DbSet<SettingCatalogRegistration> SettingCatalogRegistrations => Set<SettingCatalogRegistration>();

    public DbSet<KnownOrganization> KnownOrganizations => Set<KnownOrganization>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ConfigurationDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class ConfigurationDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ConfigurationDbContext>
{
    public ConfigurationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ConfigurationDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_config", typeof(ConfigurationDbContext).Assembly.GetName().Name!);
        return new ConfigurationDbContext(options.Options);
    }
}
