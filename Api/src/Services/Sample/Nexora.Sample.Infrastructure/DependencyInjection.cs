using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging;
using Nexora.Sample.Application.SampleItems;
using Nexora.Sample.Infrastructure.Persistence;
using Nexora.Sample.Infrastructure.Persistence.Seed;

namespace Nexora.Sample.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Sample database (with startup migrations and seeding), repositories and the Redis cache.
    /// Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddSampleInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNexoraDbContext<SampleDbContext>();
        builder.AddNexoraRedisCache();
        // A concurrent duplicate name answers like the handler's own check (409 sample.name_duplicate).
        UniqueViolations.Register("ix_sample_items_name", "sample.name_duplicate", "A sample item with this name already exists.");

        builder.Services.AddScoped<ISampleItemRepository, SampleItemRepository>();
        builder.Services.AddScoped<IDataSeeder<SampleDbContext>, SampleDataSeeder>();
        return builder;
    }
}
