using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Messaging;
using Nexora.Identity.Application;
using Nexora.Identity.Application.Administration;
using Nexora.Identity.Application.Authentication;
using Nexora.Identity.Application.LoginHistory;
using Nexora.Identity.Infrastructure.Maintenance;
using Nexora.Identity.Infrastructure.Persistence;
using Nexora.Identity.Infrastructure.Security;

namespace Nexora.Identity.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Identity database (migrations at startup), the store, password hashing, the token issuer (the
    /// private key is loaded and checked here, so a missing or weak key stops the host) and the cleanup job.
    /// Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddIdentityInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNexoraDbContext<IdentityDbContext>();

        // Redis holds the shared effective-permission cache read by the permission evaluator (RolePermissionManagement.md §1.5).
        builder.AddNexoraRedisCache();

        var jwt = builder.Configuration.GetSection(JwtIssuerOptions.SectionName).Get<JwtIssuerOptions>() ?? new JwtIssuerOptions();
        var validatorIssuer = builder.Configuration["Authentication:Issuer"];
        if (!string.Equals(jwt.Issuer, validatorIssuer, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Jwt:Issuer must equal Authentication:Issuer (the Identity Service validates its own tokens).");
        }

        builder.Services.AddSingleton<IAccessTokenIssuer>(new JwtAccessTokenIssuer(jwt));

        // Service identity (P2B-Q17): client-credentials tokens for registered internal clients.
        builder.Services.AddSingleton(jwt);
        builder.Services.AddOptions<ServiceTokenOptions>().Bind(builder.Configuration.GetSection(ServiceTokenOptions.SectionName))
            .Validate(o => o.TokenMinutes is >= 1 and <= 15 && !string.IsNullOrWhiteSpace(o.Audience) && o.Audience != jwt.Audience, "ServiceTokens: 1-15 minutes and an audience different from user tokens.")
            .ValidateOnStart();
        builder.Services.AddScoped<ServiceTokenIssuer>();

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        builder.Services.AddOptions<IdentityOptions>().Bind(builder.Configuration.GetSection(IdentityOptions.SectionName));
        builder.Services.AddOptions<BootstrapPasswordOptions>().Bind(builder.Configuration.GetSection(BootstrapPasswordOptions.SectionName));
        builder.Services.AddSingleton<IPasswordHashing, PasswordHashing>();
        builder.Services.AddScoped<IIdentityStore, IdentityStore>();
        builder.Services.AddScoped<AuthenticationService>();
        builder.Services.AddScoped<IdentityAdministrationService>();
        builder.Services.AddScoped<ILoginHistoryReader, LoginHistoryReader>();
        builder.Services.AddScoped<LoginHistoryQueries>();
        builder.Services.AddHostedService<IdentityCleanupService>();

        // Phase 3 C8: self-service password reset (R2) and the email backfill from User Administration (R4, E-C8-3).
        builder.Services.AddOptions<PasswordResetOptions>().Bind(builder.Configuration.GetSection(PasswordResetOptions.SectionName))
            .Validate(o => o.TokenMinutes is >= 5 and <= 1440 && o.MaxRequestsPerHour is >= 1 and <= 20 && o.MinimumResponseMilliseconds is >= 0 and <= 5000
                           && o.BackfillRetrySeconds is >= 1 and <= 3600 && o.TokenRetentionDays is >= 1 and <= 365
                           && Uri.TryCreate(o.ResetUrl, UriKind.Absolute, out _) && Uri.TryCreate(o.UserDirectoryAddress, UriKind.Absolute, out _) && !string.IsNullOrWhiteSpace(o.DirectoryClientId),
                "Identity:PasswordReset: TokenMinutes 5-1440, MaxRequestsPerHour 1-20, MinimumResponseMilliseconds 0-5000, BackfillRetrySeconds 1-3600, TokenRetentionDays 1-365, ResetUrl and UserDirectoryAddress absolute URLs, DirectoryClientId set.")
            .ValidateOnStart();
        var reset = builder.Configuration.GetSection(PasswordResetOptions.SectionName).Get<PasswordResetOptions>() ?? new PasswordResetOptions();
        builder.Services.AddGrpcClient<Nexora.Contracts.Protos.UserAdmin.V1.UserDirectory.UserDirectoryClient>(c =>
            c.Address = Uri.TryCreate(reset.UserDirectoryAddress, UriKind.Absolute, out var uri) ? uri : throw new InvalidOperationException("Identity:PasswordReset:UserDirectoryAddress must be configured."));
        builder.Services.AddScoped<IDirectoryContactSource, Directory.GrpcDirectoryContactSource>();
        builder.Services.AddHostedService<Directory.ContactBackfillWorker>();        return builder;
    }
}
