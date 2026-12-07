using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Nexora.BuildingBlocks.Security;
using Nexora.Identity.Application;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;

namespace Nexora.Identity.Infrastructure.Security;

/// <summary>One private signing key (section <c>Jwt:SigningKeys:{kid}</c>). Comes from the secret store only.</summary>
public sealed class PrivateSigningKeyOptions
{
    /// <summary>Path of the PKCS#8 PEM file (locally under <c>%LOCALAPPDATA%\Nexora\local-dev\keys</c>; Docker secret in production).</summary>
    public string? PrivateKeyPath { get; set; }

    /// <summary>The private key as PEM text, as an alternative to <see cref="PrivateKeyPath"/>.</summary>
    public string? PrivateKeyPem { get; set; }
}

/// <summary>Token issuing settings (section <c>Jwt</c>, IdentityAndAuthentication.md §1.3).</summary>
public sealed class JwtIssuerOptions
{
    public const string SectionName = "Jwt";

    /// <summary><c>iss</c>; must equal <c>Authentication:Issuer</c> of every validator.</summary>
    public string? Issuer { get; set; }

    public string Audience { get; set; } = "nexora-api";

    /// <summary>Access-token lifetime (Q3: 15 minutes).</summary>
    public int AccessTokenMinutes { get; set; } = 15;

    /// <summary><c>kid</c> of the key used for new tokens.</summary>
    public string? ActiveKeyId { get; set; }

    /// <summary>Private keys by key id. Only the active one is used for signing.</summary>
    public Dictionary<string, PrivateSigningKeyOptions> SigningKeys { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Signs access tokens with <see cref="JsonWebTokenHandler"/>: RS256, header <c>typ=at+jwt</c> and <c>kid</c>; claims
/// <c>iss aud sub sid org name jti iat nbf exp</c>. No roles or permissions (Q13). The private key is loaded once at
/// startup; the host refuses to start without it or with a key shorter than 3072 bits.
/// </summary>
public sealed class JwtAccessTokenIssuer : IAccessTokenIssuer
{
    private const int MinimumKeySizeBits = 3072;
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };
    private readonly JwtIssuerOptions _settings;
    private readonly SigningCredentials _credentials;

    public JwtAccessTokenIssuer(JwtIssuerOptions settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _credentials = new SigningCredentials(LoadActiveKey(settings), SecurityAlgorithms.RsaSha256);
    }

    public IssuedAccessToken Issue(IdentityUser user, UserSession session, DateTimeOffset now)
    {
        var issuedAt = now.UtcDateTime;
        var expires = issuedAt.AddMinutes(_settings.AccessTokenMinutes);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _settings.Issuer,
            Audience = _settings.Audience,
            IssuedAt = issuedAt,
            NotBefore = issuedAt,
            Expires = expires,
            TokenType = "at+jwt",
            SigningCredentials = _credentials,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                ["sid"] = session.Id.ToString(),
                [JwtRegisteredClaimNames.Name] = user.DisplayName,
                [JwtRegisteredClaimNames.Jti] = Guid.CreateVersion7().ToString(),
            },
        };

        if (session.ActiveOrganizationId != Guid.Empty)
        {
            descriptor.Claims["org"] = session.ActiveOrganizationId.ToString();
        }
        else if (user.InSetup)
        {
            // Setup session of the temporary first-time setup account (TemporarySetupAccount.md): no organisation, so
            // every permission check fails closed; only the setup API (policy on this claim) accepts the token.
            descriptor.Claims[NexoraClaimTypes.SetupSession] = "true";
        }

        return new IssuedAccessToken(_handler.CreateToken(descriptor), _settings.AccessTokenMinutes * 60);
    }

    /// <summary>Validates the settings and loads the active private key.</summary>
    public static RsaSecurityKey LoadActiveKey(JwtIssuerOptions settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Issuer) || string.IsNullOrWhiteSpace(settings.Audience))
        {
            throw new InvalidOperationException("Jwt:Issuer and Jwt:Audience must be configured.");
        }

        if (settings.AccessTokenMinutes is < 1 or > 60)
        {
            throw new InvalidOperationException("Jwt:AccessTokenMinutes must be between 1 and 60.");
        }

        if (string.IsNullOrWhiteSpace(settings.ActiveKeyId) || !settings.SigningKeys.TryGetValue(settings.ActiveKeyId, out var key))
        {
            throw new InvalidOperationException("Jwt:ActiveKeyId must name a key configured under Jwt:SigningKeys.");
        }

        var pem = !string.IsNullOrWhiteSpace(key.PrivateKeyPem) ? key.PrivateKeyPem
            : !string.IsNullOrWhiteSpace(key.PrivateKeyPath) && File.Exists(key.PrivateKeyPath) ? File.ReadAllText(key.PrivateKeyPath)
            : throw new InvalidOperationException($"The private key '{settings.ActiveKeyId}' has no PrivateKeyPem and its PrivateKeyPath does not exist.");

        // Kept for the lifetime of the host: the security key signs with this instance.
        var rsa = RSA.Create();
        rsa.ImportFromPem(pem);
        if (rsa.KeySize < MinimumKeySizeBits)
        {
            throw new InvalidOperationException($"The private key '{settings.ActiveKeyId}' has {rsa.KeySize} bits; at least {MinimumKeySizeBits} are required.");
        }

        return new RsaSecurityKey(rsa) { KeyId = settings.ActiveKeyId };
    }
}
