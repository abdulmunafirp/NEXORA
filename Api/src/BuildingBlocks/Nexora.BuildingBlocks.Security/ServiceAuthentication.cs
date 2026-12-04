using System.Security.Claims;
using Grpc.Core;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Nexora.BuildingBlocks.Security;

/// <summary>Validation of service tokens (section <c>ServiceAuthentication</c>, P2B-Q17).</summary>
public sealed class ServiceAuthenticationOptions
{
    public const string SectionName = "ServiceAuthentication";

    /// <summary>Audience of service tokens (the Identity Service's <c>ServiceTokens:Audience</c>).</summary>
    public string Audience { get; set; } = "nexora-internal";
}

/// <summary>
/// Service identity (Phase2B_Overview.md §6.1, P2B-Q17): a second bearer scheme that accepts only tokens of registered
/// service clients (audience <c>nexora-internal</c>, claims <c>client_id</c> and <c>nexora_perm</c>). Ordinary endpoints keep
/// the user scheme, so a service token is refused there; internal gRPC services opt in with
/// <c>[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]</c> and check the permission per method.
/// </summary>
public static partial class ServiceIdentity
{
    public const string Scheme = "ServiceToken";

    /// <summary>User tokens and service tokens (for internal gRPC services).</summary>
    public const string Schemes = JwtBearerDefaults.AuthenticationScheme + "," + Scheme;

    public const string ClientIdClaim = "client_id";
    public const string PermissionClaim = "nexora_perm";

    /// <summary>Registers the service-token scheme with the issuer and public keys of the user scheme. Call after <c>AddNexoraSecurity</c>.</summary>
    public static IHostApplicationBuilder AddNexoraServiceAuthentication(this IHostApplicationBuilder builder)
    {
        var users = builder.Configuration.GetSection(JwtAuthenticationOptions.SectionName).Get<JwtAuthenticationOptions>() ?? new JwtAuthenticationOptions();
        var service = builder.Configuration.GetSection(ServiceAuthenticationOptions.SectionName).Get<ServiceAuthenticationOptions>() ?? new ServiceAuthenticationOptions();
        if (string.IsNullOrWhiteSpace(service.Audience) || service.Audience == users.Audience)
        {
            throw new InvalidOperationException("ServiceAuthentication:Audience must be set and differ from the user token audience.");
        }

        builder.Services.AddAuthentication().AddJwtBearer(Scheme, jwt =>
        {
            jwt.MapInboundClaims = false;
            jwt.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = users.Issuer, ValidateAudience = true, ValidAudience = service.Audience, ValidateLifetime = true,
                RequireExpirationTime = true, RequireSignedTokens = true, ValidateIssuerSigningKey = true, TryAllIssuerSigningKeys = false,
                IssuerSigningKeys = SecurityServiceCollectionExtensions.LoadPublicKeys(users), ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ValidTypes = [SecurityServiceCollectionExtensions.AccessTokenType], ClockSkew = TimeSpan.FromSeconds(users.ClockSkewSeconds), NameClaimType = ClientIdClaim,
            };
            jwt.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    if (string.IsNullOrEmpty(context.Principal?.FindFirst(ClientIdClaim)?.Value))
                    {
                        context.Fail("The service token has no 'client_id' claim.");
                    }

                    return Task.CompletedTask;
                },
            };
        });
        return builder;
    }

    /// <summary>The client id when the request carries a service token; null for user tokens.</summary>
    public static string? ClientId(ClaimsPrincipal? principal) => principal?.FindFirst(ClientIdClaim)?.Value;

    /// <summary>
    /// For an internal gRPC method: a service caller must hold <paramref name="permission"/> in its token (else
    /// PermissionDenied); the call is logged with the client id. Returns true for a service caller, false for a user caller.
    /// </summary>
    public static bool EnsureServicePermission(HttpContext http, string method, string permission)
    {
        if (ClientId(http.User) is not { } clientId)
        {
            return false;
        }

        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ServiceIdentity));
        if (!http.User.FindAll(PermissionClaim).Any(c => c.Value == permission))
        {
            LogDenied(logger, clientId, method, permission);
            throw new RpcException(new Status(StatusCode.PermissionDenied, $"The service client lacks '{permission}'."));
        }

        LogCall(logger, clientId, method);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Service client {ClientId} called {Method}.")]
    private static partial void LogCall(ILogger logger, string clientId, string method);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Service client {ClientId} was refused {Method}: permission {Permission} missing.")]
    private static partial void LogDenied(ILogger logger, string clientId, string method, string permission);
}
