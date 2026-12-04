using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure.Caching;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Nexora.BuildingBlocks.Infrastructure;

/// <summary>Registration helpers for persistence and caching.</summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Name of the readiness health-check tag. Readiness checks verify external dependencies.</summary>
    public const string ReadinessTag = "ready";

    /// <summary>Standard connection-string names.</summary>
    public static class ConnectionStringNames
    {
        public const string Database = "Database";

        /// <summary>
        /// Optional owner login used only for startup migrations and seeding, so the runtime login (<see cref="Database"/>)
        /// needs no DDL rights (e.g. the Audit Service, AuditTrail.md §1.2). When absent, <see cref="Database"/> is used.
        /// </summary>
        public const string DatabaseOwner = "DatabaseOwner";
        public const string Redis = "Redis";
        public const string RabbitMq = "RabbitMq";
    }

    /// <summary>
    /// Applies the NEXORA PostgreSQL conventions to a DbContext: snake_case names and a dedicated migrations history table.
    /// </summary>
    /// <remarks>
    /// A retrying execution strategy is deliberately not enabled: the Wolverine transactional outbox opens its own
    /// transaction, which retrying strategies reject. Transient failures are handled by message retry policies instead.
    /// </remarks>
    public static DbContextOptionsBuilder UseNexoraPostgres(
        this DbContextOptionsBuilder options,
        string connectionString,
        string migrationsAssembly,
        Action<NpgsqlDbContextOptionsBuilder>? configureNpgsql = null)
    {
        options
            .UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsAssembly(migrationsAssembly);
                npgsql.MigrationsHistoryTable("__ef_migrations_history");
                configureNpgsql?.Invoke(npgsql);
            })
            .UseSnakeCaseNamingConvention();
        return options;
    }

    /// <summary>
    /// Registers the audit interceptor, startup migrations and seeding for <typeparamref name="TContext"/>,
    /// plus a PostgreSQL readiness check.
    /// </summary>
    public static IHostApplicationBuilder AddNexoraDatabaseStartup<TContext>(
        this IHostApplicationBuilder builder,
        string connectionString)
        where TContext : DbContext
    {
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton<ICurrentUser, AnonymousCurrentUser>();
        builder.Services.TryAddSingleton<AuditableEntityInterceptor>();

        // Data scope (DataAccessScopes.md §1.2): one holder per request/message scope, loaded by the Security building block;
        // the write check is a no-op for contexts that are not IDataScopedDbContext.
        builder.Services.TryAddScoped<IDataScope, DataScopeState>();
        builder.Services.TryAddSingleton<DataScopeSaveChangesInterceptor>();
        builder.Services.AddOptions<DatabaseStartupOptions>()
            .Bind(builder.Configuration.GetSection(DatabaseStartupOptions.SectionName));
        builder.Services.AddHostedService<DatabaseMigrationHostedService<TContext>>();
        builder.Services.AddHealthChecks()
            .AddNpgSql(connectionString, name: "postgresql", tags: [ReadinessTag]);
        return builder;
    }

    /// <summary>Registers Redis as the distributed cache and <see cref="ICacheService"/>, plus a Redis readiness check.</summary>
    public static IHostApplicationBuilder AddNexoraRedisCache(this IHostApplicationBuilder builder)
    {
        var connectionString = builder.Configuration.GetRequiredConnectionString(ConnectionStringNames.Redis);

        builder.Services.AddOptions<CacheOptions>().Bind(builder.Configuration.GetSection(CacheOptions.SectionName));
        builder.Services.AddStackExchangeRedisCache(redis => redis.Configuration = connectionString);
        builder.Services.TryAddSingleton<ICacheService, RedisCacheService>();
        builder.Services.AddHealthChecks()
            .AddRedis(connectionString, name: "redis", tags: [ReadinessTag]);
        return builder;
    }
}
