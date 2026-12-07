using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.UserAdmin.Application.Authorization;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Setup;
using Nexora.UserAdmin.Application.Users;
using Nexora.UserAdmin.Infrastructure.Authorization;
using Nexora.UserAdmin.Infrastructure.Persistence;
using Nexora.UserAdmin.Infrastructure.Persistence.Seed;
using Nexora.UserAdmin.Infrastructure.Startup;

namespace Nexora.UserAdmin.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the User Administration database (migrations + reference data at startup), the module repositories,
    /// the Redis cache of effective permissions (eviction) and the post-start initialiser (sample hierarchy, bootstrap
    /// administrator, own permission catalogue). Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddUserAdminInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNexoraDbContext<UserAdminDbContext>();
        builder.AddNexoraRedisCache();
        UserAdminUniqueConstraints.Register();

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        // Instances in one scope share the scoped DbContext, so they see the same unit of work.
        builder.Services.AddScoped<IOrganizationRepository, OrganizationRepository>();
        builder.Services.AddScoped<IOrganizationLookup, OrganizationRepository>();
        builder.Services.AddScoped<IUserRepository, UserRepository>();
        builder.Services.AddScoped<ISetupRepository, SetupRepository>();
        builder.Services.AddScoped<IUserAvatarRepository, UserAvatarRepository>();
        builder.Services.AddOptions<ProfileOptions>()
            .Bind(builder.Configuration.GetSection(ProfileOptions.SectionName))
            .Validate(o => o.MaxAvatarBytes is >= ProfileOptions.MinAvatarBytes and <= ProfileOptions.UpperAvatarBytes, $"Profile:MaxAvatarBytes must be between {ProfileOptions.MinAvatarBytes} and {ProfileOptions.UpperAvatarBytes}.")
            .ValidateOnStart();
        builder.Services.AddScoped<IOrganizationAssignmentCheck, UserRepository>();
        builder.Services.AddScoped<IAuthorizationRepository, AuthorizationRepository>();
        // Phase 3 C7 (E-C7-2): UserDirectory gRPC for the Notification service.
        builder.Services.AddScoped<IUserDirectoryReader, UserDirectoryReader>();
        builder.Services.AddScoped<IPermissionCacheEvictor, RedisPermissionCacheEvictor>();
        builder.Services.AddScoped<PermissionCatalogRegistrar>();
        builder.Services.AddScoped<EffectivePermissionsService>();
        builder.Services.AddScoped<IPermissionSource, InProcessPermissionSource>();
        builder.Services.AddScoped<DataScopeService>();
        builder.Services.AddScoped<DataScopeUnitEviction>();
        builder.Services.AddSingleton<IRouteRegistry, EmbeddedRouteRegistry>();
        builder.Services.AddScoped<IDataSeeder<UserAdminDbContext>, OrganizationReferenceDataSeeder>();
        builder.Services.AddScoped<IDataSeeder<UserAdminDbContext>, AuthorizationReferenceDataSeeder>();

        builder.Services.Configure<BootstrapOptions>(builder.Configuration.GetSection(BootstrapOptions.SectionName));
        builder.Services.Configure<SetupAccountOptions>(builder.Configuration.GetSection(SetupAccountOptions.SectionName));
        builder.Services.Configure<SampleSeedOptions>(builder.Configuration.GetSection(SampleSeedOptions.SectionName));
        builder.Services.Configure<ProvisioningOptions>(builder.Configuration.GetSection(ProvisioningOptions.SectionName));
        builder.Services.AddHostedService<UserAdminStartupInitializer>();
        return builder;
    }
}
