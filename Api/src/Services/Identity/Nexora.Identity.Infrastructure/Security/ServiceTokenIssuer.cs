using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;

namespace Nexora.Identity.Infrastructure.Security;

/// <summary>One registered service client (section <c>ServiceClients:{clientId}</c>). The secret comes from the secret store only.</summary>
public sealed class ServiceClientOptions
{
    /// <summary>Client secret (user secrets locally, a Docker secret in production); never in files of the repository.</summary>
    public string? Secret { get; set; }

    /// <summary>The fixed permissions carried by the client's tokens.</summary>
    public List<string> Permissions { get; set; } = [];
}

/// <summary>Service tokens (section <c>ServiceTokens</c>, Phase2B_Overview.md §6.1 P2B-Q17).</summary>
public sealed class ServiceTokenOptions
{
    public const string SectionName = "ServiceTokens";

    /// <summary>Audience of service tokens; different from user tokens so ordinary endpoints refuse them.</summary>
    public string Audience { get; set; } = "nexora-internal";

    public int TokenMinutes { get; set; } = 5;

    /// <summary>Registered clients by client id.</summary>
    public Dictionary<string, ServiceClientOptions> Clients { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>A service token answer.</summary>
public sealed record ServiceTokenResult(string AccessToken, int ExpiresIn);

/// <summary>
/// Client-credentials tokens for registered service clients (P2B-Q17): short-lived RS256 tokens with audience
/// <c>nexora-internal</c>, claims <c>sub</c> = <c>client_id</c> = the client id and <c>nexora_perm</c> = its fixed
/// permissions; no organisation, no session. A wrong secret or unknown client is refused generically and audited.
/// </summary>
public sealed partial class ServiceTokenIssuer(
    JwtIssuerOptions jwt, IOptions<ServiceTokenOptions> options, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider timeProvider, ILogger<ServiceTokenIssuer> logger)
{
    public const string ClientIdClaim = "client_id";
    public const string PermissionClaim = "nexora_perm";

    private static readonly JsonWebTokenHandler Handler = new() { SetDefaultTimesOnTokenCreation = false };
    private readonly Lazy<SigningCredentials> _credentials = new(() => new SigningCredentials(JwtAccessTokenIssuer.LoadActiveKey(jwt), SecurityAlgorithms.RsaSha256));

    /// <summary>A token for a valid client and secret; null otherwise (the caller answers a generic 401).</summary>
    public async Task<ServiceTokenResult?> IssueAsync(string clientId, string secret, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Clients.TryGetValue(clientId, out var client) || string.IsNullOrEmpty(client.Secret) || !SecretMatches(client.Secret, secret))
        {
            LogRefused(logger, clientId.Length > 100 ? clientId[..100] : clientId);
            await audit.RecordAsync(new AuditEntry
            {
                Category = AuditCategories.Security,
                Action = "identity.service-token.denied",
                Outcome = AuditOutcomes.Denied,
                Summary = "A service token was refused (unknown client or wrong secret).",
                EntityType = "ServiceClient",
                EntityId = clientId.Length > 100 ? clientId[..100] : clientId,
            }, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return null;
        }

        LogIssued(logger, clientId);
        return new ServiceTokenResult(Create(clientId, client.Permissions, settings), settings.TokenMinutes * 60);
    }

    /// <summary>
    /// Phase 3 C8 (E-C8-3): a token for one of Identity's own registered clients, issued in-process (no secret, no HTTP
    /// call to itself) – used by the email backfill to call User Administration. Unknown client → exception.
    /// </summary>
    public string IssueInternal(string clientId)
    {
        var settings = options.Value;
        if (!settings.Clients.TryGetValue(clientId, out var client))
        {
            throw new InvalidOperationException($"ServiceTokens:Clients:{clientId} is not configured.");
        }

        LogIssued(logger, clientId);
        return Create(clientId, client.Permissions, settings);
    }
    private string Create(string clientId, IReadOnlyList<string> permissions, ServiceTokenOptions settings)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return Handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = settings.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(settings.TokenMinutes),
            TokenType = "at+jwt",
            SigningCredentials = _credentials.Value,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = clientId,
                [ClientIdClaim] = clientId,
                [PermissionClaim] = permissions.ToArray(),
                [JwtRegisteredClaimNames.Jti] = Guid.CreateVersion7().ToString(),
            },
        });
    }

    /// <summary>Constant-time comparison of the SHA-256 hashes (equal length whatever the input).</summary>
    private static bool SecretMatches(string expected, string actual) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(expected)), SHA256.HashData(Encoding.UTF8.GetBytes(actual ?? string.Empty)));

    [LoggerMessage(Level = LogLevel.Information, Message = "Service token issued to client {ClientId}.")]
    private static partial void LogIssued(ILogger logger, string clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Service token refused for client {ClientId}.")]
    private static partial void LogRefused(ILogger logger, string clientId);
}
