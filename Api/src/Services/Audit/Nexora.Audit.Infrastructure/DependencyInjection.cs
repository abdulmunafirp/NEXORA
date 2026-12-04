using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nexora.Audit.Application.AuditRecords;
using Nexora.Audit.Application.Users;
using Nexora.Audit.Infrastructure.Persistence;
using Nexora.Audit.Infrastructure.Startup;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Messaging;

namespace Nexora.Audit.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the audit database (migrations run on <c>ConnectionStrings:DatabaseOwner</c>), the append-only store
    /// and the partition maintenance job. Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddAuditInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNexoraDbContext<AuditDbContext>();

        // Redis holds the shared effective-permission cache read by the permission evaluator (RolePermissionManagement.md §1.5).
        builder.AddNexoraRedisCache();
        builder.Services.AddScoped<IAuditRecordStore, AuditRecordStore>();
        builder.Services.AddScoped<IUserDirectory, UserDirectoryStore>();
        builder.Services.AddOptions<AuditMaintenanceOptions>()
            .Bind(builder.Configuration.GetSection(AuditMaintenanceOptions.SectionName))
            .Validate(o => o.RetentionMonths >= 1 && o.PartitionsAhead >= 1 && o.IntervalHours >= 1, "Invalid Audit maintenance settings.")
            .ValidateOnStart();

        // Registered after the database startup service, so the first run sees the migrated schema.
        builder.Services.AddHostedService<AuditPartitionMaintenanceService>();
        builder.Services.AddHostedService<UserDirectoryStartupService>();
        return builder;
    }
}
