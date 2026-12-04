using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Nexora.BuildingBlocks.Infrastructure.Persistence;

/// <summary>
/// Seeds reference or bootstrap data for a service database. Seeders run after migrations at startup
/// and must be idempotent: running them again must not create duplicates.
/// </summary>
/// <typeparam name="TContext">DbContext the seeder writes to.</typeparam>
public interface IDataSeeder<in TContext>
    where TContext : DbContext
{
    /// <summary>Order in which seeders run (lowest first).</summary>
    int Order { get; }

    Task SeedAsync(TContext context, CancellationToken cancellationToken);
}

/// <summary>Startup database settings (section <c>Database</c>).</summary>
public sealed class DatabaseStartupOptions
{
    public const string SectionName = "Database";

    /// <summary>Apply pending EF Core migrations at startup.</summary>
    public bool ApplyMigrationsOnStartup { get; set; } = true;

    /// <summary>Run registered <see cref="IDataSeeder{TContext}"/> instances at startup.</summary>
    public bool SeedOnStartup { get; set; } = true;

    /// <summary>Attempts to reach the database before giving up (the database container may still be starting).</summary>
    public int StartupRetryCount { get; set; } = 10;

    /// <summary>Delay between startup attempts, in seconds.</summary>
    public int StartupRetryDelaySeconds { get; set; } = 3;
}

/// <summary>
/// Applies pending migrations and runs seeders when the service starts.
/// EF Core takes a database lock during migration, so several replicas starting together are safe.
/// Register it before the messaging host so the schema exists before message processing begins.
/// When <c>ConnectionStrings:DatabaseOwner</c> is configured, migrations and seeders use that owner login and the
/// runtime context keeps <c>ConnectionStrings:Database</c> (which then needs no DDL rights).
/// </summary>
/// <typeparam name="TContext">DbContext to migrate.</typeparam>
public sealed partial class DatabaseMigrationHostedService<TContext>(
    IServiceScopeFactory scopeFactory,
    IOptions<DatabaseStartupOptions> options,
    IConfiguration configuration,
    ILogger<DatabaseMigrationHostedService<TContext>> logger)
    : IHostedService
    where TContext : DbContext
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.ApplyMigrationsOnStartup && !settings.SeedOnStartup)
        {
            return;
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await MigrateAndSeedAsync(settings, cancellationToken);
                return;
            }
            catch (Exception ex) when (attempt < settings.StartupRetryCount && ex is not OperationCanceledException)
            {
                LogStartupRetry(logger, typeof(TContext).Name, attempt, settings.StartupRetryCount, ex);
                await Task.Delay(TimeSpan.FromSeconds(settings.StartupRetryDelaySeconds), cancellationToken);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task MigrateAndSeedAsync(DatabaseStartupOptions settings, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TContext>();

        // This scoped context instance is used only for startup work and is disposed afterwards, so switching its
        // connection to the owner login does not affect the runtime contexts.
        var ownerConnection = configuration.GetConnectionString(
            InfrastructureServiceCollectionExtensions.ConnectionStringNames.DatabaseOwner);
        if (!string.IsNullOrWhiteSpace(ownerConnection))
        {
            context.Database.SetConnectionString(ownerConnection);
            LogUsingOwnerConnection(logger, typeof(TContext).Name);
        }

        if (settings.ApplyMigrationsOnStartup)
        {
            await context.Database.MigrateAsync(cancellationToken);
            LogMigrated(logger, typeof(TContext).Name);
        }

        if (!settings.SeedOnStartup)
        {
            return;
        }

        var seeders = scope.ServiceProvider.GetServices<IDataSeeder<TContext>>().OrderBy(s => s.Order);
        foreach (var seeder in seeders)
        {
            await seeder.SeedAsync(context, cancellationToken);
            LogSeeded(logger, seeder.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database startup for {Context} failed (attempt {Attempt} of {MaxAttempts}); retrying.")]
    private static partial void LogStartupRetry(ILogger logger, string context, int attempt, int maxAttempts, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database startup for {Context} uses the owner connection (DatabaseOwner).")]
    private static partial void LogUsingOwnerConnection(ILogger logger, string context);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database migrations applied for {Context}.")]
    private static partial void LogMigrated(ILogger logger, string context);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeder {Seeder} completed.")]
    private static partial void LogSeeded(ILogger logger, string seeder);
}
