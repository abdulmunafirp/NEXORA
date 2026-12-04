using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure;

namespace Nexora.Sample.Infrastructure.Persistence;

/// <summary>
/// Used only by <c>dotnet ef</c> to generate migrations. It never connects to a database,
/// so the connection string contains no credentials.
/// </summary>
internal sealed class SampleDbContextDesignTimeFactory : IDesignTimeDbContextFactory<SampleDbContext>
{
    private const string DesignTimeConnectionString = "Host=localhost;Database=nexora_sample";

    public SampleDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SampleDbContext>();
        options.UseNexoraPostgres(DesignTimeConnectionString, typeof(SampleDbContext).Assembly.GetName().Name!);
        return new SampleDbContext(options.Options, new DataScopeState());
    }
}
