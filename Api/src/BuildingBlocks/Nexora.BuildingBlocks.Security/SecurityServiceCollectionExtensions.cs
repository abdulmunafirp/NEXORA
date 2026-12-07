using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.UserAdmin.V1;

namespace Nexora.BuildingBlocks.Security;

/// <summary>One public signing key of the Identity Service (section <c>Authentication:SigningKeys</c>).</summary>
public sealed class SigningKeyOptions
{
    /// <summary>Key id; must match the <c>kid</c> header of the tokens signed with this key.</summary>
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Path of a PEM file with the public key (SubjectPublicKeyInfo). Use this or <see cref="PublicKeyPem"/>.</summary>
    public string? PublicKeyPath { get; set; }

    /// <summary>The public key as PEM text (for example from a mounted secret or environment variable).</summary>
    public string? PublicKeyPem { get; set; }
}

/// <summary>
/// Access-token validation settings (section <c>Authentication</c>, IdentityAndAuthentication.md §1.3). Tokens are
/// issued only by the NEXORA Identity Service; validators hold its public keys and never call it.
/// </summary>
public sealed class JwtAuthenticationOptions
{
    public const string SectionName = "Authentication";

    /// <summary>Minimum RSA key size accepted for token signatures.</summary>
    public const int MinimumKeySizeBits = 3072;

    /// <summary>Expected <c>iss</c> claim (the Identity Service's <c>Jwt:Issuer</c>).</summary>
    public string? Issuer { get; set; }

    /// <summary>Expected <c>aud</c> claim.</summary>
    public string? Audience { get; set; } = "nexora-api";

    /// <summary>Allowed clock difference when checking token lifetime, in seconds.</summary>
    public int ClockSkewSeconds { get; set; } = 30;

    /// <summary>Public keys of the Identity Service. During a rotation both the old and the new key are listed.</summary>
    public List<SigningKeyOptions> SigningKeys { get; set; } = [];
}

/// <summary>Registration helpers for authentication and authorization.</summary>
public static class SecurityServiceCollectionExtensions
{
    /// <summary>The only access-token type accepted (RFC 9068).</summary>
    public const string AccessTokenType = "at+jwt";

    /// <summary>
    /// Opt-in second bearer scheme for the first-time setup endpoints only (TemporarySetupAccount.md): the same
    /// validation as the default scheme but without the <c>org</c> requirement, so a setup-session token (no
    /// organisation) can authenticate there. Every other endpoint keeps the default scheme and refuses such tokens.
    /// </summary>
    public const string SetupSessionScheme = "NexoraSetupSession";

    private static readonly string[] RequiredClaims =
    [
        NexoraClaimTypes.Subject, NexoraClaimTypes.Session, NexoraClaimTypes.Organization, NexoraClaimTypes.TokenId,
    ];

    private static readonly string[] SetupSessionRequiredClaims =
    [
        NexoraClaimTypes.Subject, NexoraClaimTypes.Session, NexoraClaimTypes.TokenId,
    ];

    /// <summary>
    /// Registers JWT bearer validation of Identity Service tokens (RS256 only, <c>typ=at+jwt</c>, key chosen by
    /// <c>kid</c> from the configured public keys, required claims <c>sub</c>/<c>sid</c>/<c>org</c>/<c>jti</c>),
    /// permission-based authorization, a fallback policy that requires an authenticated user on every endpoint,
    /// and <see cref="ICurrentUser"/>. The host refuses to start without an issuer, an audience and at least one
    /// public key of at least 3072 bits; there is no development fallback.
    /// </summary>
    /// <param name="builder">Host builder.</param>
    /// <param name="requireAuthenticatedUserByDefault">
    /// Apply a fallback policy requiring an authenticated user on every endpoint without explicit authorization metadata.
    /// Services keep this on; the API Gateway turns it off because Ocelot authorizes per route.
    /// </param>
    public static IHostApplicationBuilder AddNexoraSecurity(
        this IHostApplicationBuilder builder,
        bool requireAuthenticatedUserByDefault = true)
    {
        var settings = builder.Configuration.GetSection(JwtAuthenticationOptions.SectionName).Get<JwtAuthenticationOptions>()
            ?? new JwtAuthenticationOptions();
        var signingKeys = LoadSigningKeys(settings);

        builder.Services.AddHttpContextAccessor();
        builder.Services.RemoveAll<ICurrentUser>();
        builder.Services.AddSingleton<ICurrentUser, HttpCurrentUser>();

        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, jwt => ConfigureJwtBearer(jwt, settings, signingKeys, RequiredClaims));

        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, PermissionAuthorizationResultHandler>();
        builder.Services.TryAddSingleton<IPermissionEvaluator, DenyAllPermissionEvaluator>();
        builder.Services.TryAddScoped<IPermissionGuard, PermissionGuard>();
        var authorization = builder.Services.AddAuthorizationBuilder();
        if (requireAuthenticatedUserByDefault)
        {
            authorization.SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        }

        return builder;
    }

    /// <summary>
    /// Registers <see cref="SetupSessionScheme"/> (call after <see cref="AddNexoraSecurity"/>; User Administration only).
    /// It is never the default scheme: only an authorization policy that names it uses it, and that policy must also
    /// require the <c>nexora_setup</c> claim (TemporarySetupAccount.md).
    /// </summary>
    public static IHostApplicationBuilder AddNexoraSetupSessionAuthentication(this IHostApplicationBuilder builder)
    {
        var settings = builder.Configuration.GetSection(JwtAuthenticationOptions.SectionName).Get<JwtAuthenticationOptions>()
            ?? new JwtAuthenticationOptions();
        var signingKeys = LoadSigningKeys(settings);
        builder.Services.AddAuthentication()
            .AddJwtBearer(SetupSessionScheme, jwt => ConfigureJwtBearer(jwt, settings, signingKeys, SetupSessionRequiredClaims));
        return builder;
    }

    /// <summary>Configuration key of the local grant-all switch.</summary>
    public const string DevelopmentGrantAllKey = "Security:DevelopmentGrantAll";

    /// <summary>
    /// Runtime permission evaluation for a service (RolePermissionManagement.md §1.5): effective permissions from the
    /// Redis cache (the service must register Redis, see <c>AddNexoraRedisCache</c>), on a miss from User
    /// Administration's gRPC <c>PermissionService</c> at <c>Authorization:PermissionServiceAddress</c>. User
    /// Administration passes <paramref name="useRemoteSource"/> = false and registers its in-process loader.
    /// <para>
    /// <c>Security:DevelopmentGrantAll=true</c> grants every permission to any authenticated user instead. It is off by
    /// default, allowed only in the Development environment (the host refuses to start otherwise) and logged at start.
    /// </para>
    /// </summary>
    public static IHostApplicationBuilder AddNexoraPermissionEvaluation(this IHostApplicationBuilder builder, bool useRemoteSource = true)
    {
        var section = builder.Configuration.GetSection(PermissionEvaluationOptions.SectionName);
        builder.Services.AddOptions<PermissionEvaluationOptions>().Bind(section)
            .Validate(o => o.CacheTtlSeconds > 0 && o.CacheTimeoutMilliseconds > 0 && o.CallTimeoutSeconds > 0 && o.CatalogRepublishIntervalMinutes > 0, "Invalid Authorization settings.")
            .ValidateOnStart();

        if (builder.Configuration.GetValue<bool>(DevelopmentGrantAllKey))
        {
            if (!builder.Environment.IsDevelopment())
            {
                throw new InvalidOperationException($"'{DevelopmentGrantAllKey}' can only be enabled in the Development environment.");
            }

            builder.Services.Replace(ServiceDescriptor.Singleton<IPermissionEvaluator, DevelopmentPermissionEvaluator>());
            builder.Services.AddHostedService<DevelopmentGrantAllWarning>();
            return builder;
        }

        builder.Services.Replace(ServiceDescriptor.Scoped<IPermissionEvaluator, CachedPermissionEvaluator>());
        if (useRemoteSource)
        {
            var address = section.Get<PermissionEvaluationOptions>()?.PermissionServiceAddress;
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
            {
                throw new InvalidOperationException($"'{PermissionEvaluationOptions.SectionName}:PermissionServiceAddress' must be configured.");
            }

            builder.Services.AddGrpcClient<PermissionService.PermissionServiceClient>(client => client.Address = uri);
            builder.Services.TryAddScoped<IPermissionSource, GrpcPermissionSource>();
        }

        return builder;
    }

    /// <summary>
    /// Data-scope enforcement for a service with scoped entities (DataAccessScopes.md §1.2): the request's scope is
    /// loaded by <c>UseNexoraDataScope()</c> from Redis or User Administration's gRPC <c>GetDataScope</c> (same address,
    /// cache TTL and timeouts as the permission evaluation). Call after <see cref="AddNexoraPermissionEvaluation"/>.
    /// </summary>
    public static IHostApplicationBuilder AddNexoraDataScope(this IHostApplicationBuilder builder)
    {
        var address = builder.Configuration.GetSection(PermissionEvaluationOptions.SectionName).Get<PermissionEvaluationOptions>()?.PermissionServiceAddress;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"'{PermissionEvaluationOptions.SectionName}:PermissionServiceAddress' must be configured for data scopes.");
        }

        builder.Services.TryAddScoped<IDataScope, DataScopeState>();
        if (!builder.Services.Any(d => d.ServiceType == typeof(PermissionService.PermissionServiceClient)))
        {
            builder.Services.AddGrpcClient<PermissionService.PermissionServiceClient>(client => client.Address = uri);
        }

        builder.Services.TryAddScoped<IDataScopeSource, GrpcDataScopeSource>();
        builder.Services.TryAddScoped<CachedDataScopeLoader>();
        return builder;
    }

    /// <summary>Reads and checks the configured public keys. Fails at startup on any configuration problem.</summary>
    internal static List<RsaSecurityKey> LoadPublicKeys(JwtAuthenticationOptions settings) => LoadSigningKeys(settings);

    private static List<RsaSecurityKey> LoadSigningKeys(JwtAuthenticationOptions settings)
    {
        const string section = JwtAuthenticationOptions.SectionName;
        if (string.IsNullOrWhiteSpace(settings.Issuer) || string.IsNullOrWhiteSpace(settings.Audience))
        {
            throw new InvalidOperationException($"'{section}:Issuer' and '{section}:Audience' must be configured.");
        }

        if (settings.SigningKeys.Count == 0)
        {
            throw new InvalidOperationException($"At least one public key must be configured in '{section}:SigningKeys'.");
        }

        var keys = new List<RsaSecurityKey>();
        foreach (var key in settings.SigningKeys)
        {
            if (string.IsNullOrWhiteSpace(key.KeyId))
            {
                throw new InvalidOperationException($"Every entry in '{section}:SigningKeys' needs a KeyId.");
            }

            var pem = !string.IsNullOrWhiteSpace(key.PublicKeyPem) ? key.PublicKeyPem
                : !string.IsNullOrWhiteSpace(key.PublicKeyPath) && File.Exists(key.PublicKeyPath) ? File.ReadAllText(key.PublicKeyPath)
                : throw new InvalidOperationException($"Public key '{key.KeyId}' has no PublicKeyPem and its PublicKeyPath does not exist.");

            // The RSA instance stays alive for the lifetime of the host (the security key keeps using it).
            var rsa = RSA.Create();
            rsa.ImportFromPem(pem);
            if (rsa.KeySize < JwtAuthenticationOptions.MinimumKeySizeBits)
            {
                throw new InvalidOperationException($"Public key '{key.KeyId}' has {rsa.KeySize} bits; at least {JwtAuthenticationOptions.MinimumKeySizeBits} are required.");
            }

            keys.Add(new RsaSecurityKey(rsa) { KeyId = key.KeyId });
        }

        return keys;
    }

    private static void ConfigureJwtBearer(JwtBearerOptions jwt, JwtAuthenticationOptions settings, List<RsaSecurityKey> signingKeys, string[] requiredClaims)
    {
        jwt.MapInboundClaims = false;
        var validation = jwt.TokenValidationParameters;
        validation.ValidateIssuer = true;
        validation.ValidIssuer = settings.Issuer;
        validation.ValidateAudience = true;
        validation.ValidAudience = settings.Audience;
        validation.ValidateLifetime = true;
        validation.RequireExpirationTime = true;
        validation.RequireSignedTokens = true;
        validation.ValidateIssuerSigningKey = true;
        validation.IssuerSigningKeys = signingKeys;
        validation.TryAllIssuerSigningKeys = false; // the key is chosen by 'kid' only
        validation.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];
        validation.ValidTypes = [AccessTokenType];
        validation.ClockSkew = TimeSpan.FromSeconds(settings.ClockSkewSeconds);
        validation.NameClaimType = NexoraClaimTypes.Subject;

        jwt.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                var missing = requiredClaims.FirstOrDefault(claim => string.IsNullOrEmpty(context.Principal?.FindFirst(claim)?.Value));
                if (missing is not null)
                {
                    context.Fail($"The access token has no '{missing}' claim.");
                }

                return Task.CompletedTask;
            },
            OnAuthenticationFailed = context =>
            {
                // The reason is logged, never returned to the client (§1.7). Only the exception type and message are
                // logged: IdentityModel hides token contents (PII) in its messages.
                BearerLog.TokenRejected(
                    context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(BearerLog)),
                    context.Exception.GetType().Name,
                    context.Exception.Message);
                return Task.CompletedTask;
            },
            OnChallenge = async context =>
            {
                if (context.Request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) == true)
                {
                    return; // gRPC clients read the status from the default challenge (401 -> Unauthenticated)
                }

                context.HandleResponse();
                await BearerChallenge.WriteAsync(context.HttpContext, context.AuthenticateFailure);
            },
        };
    }
}

/// <summary>Logs a warning at every start while <c>Security:DevelopmentGrantAll</c> is on.</summary>
internal sealed partial class DevelopmentGrantAllWarning(ILogger<DevelopmentGrantAllWarning> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        LogGrantAll(logger);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Security:DevelopmentGrantAll is ON: every authenticated user holds every permission. Never use this outside local development.")]
    private static partial void LogGrantAll(ILogger logger);
}

internal static partial class BearerLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Bearer token rejected: {Reason} ({Detail}).")]
    public static partial void TokenRejected(ILogger logger, string reason, string detail);
}
