// NEXORA runtime test helper (not a unit test): prints crafted access tokens, one "label=token" line per case,
// for the token-rejection checks of the Identity suite (IdentityAndAuthentication.md §2 "Login and tokens").
//   dotnet run -- <private-key-pem-path> <kid> <issuer> <audience> <sub> <sid> <org>
// Also used by Setup.Tests.ps1 ("setup-session": no org, claim nexora_setup).
// "valid" is a positive control signed exactly like the Identity Service signs; every other case breaks one rule.
// The private key is the local development key; the tool never prints or stores it.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

if (args.Length < 7)
{
    Console.Error.WriteLine("usage: TokenForge <private-key-pem-path> <kid> <issuer> <audience> <sub> <sid> <org>");
    return 1;
}

var (keyPath, kid, issuer, audience, sub, sid, org) = (args[0], args[1], args[2], args[3], args[4], args[5], args[6]);
using var rsa = RSA.Create();
rsa.ImportFromPem(File.ReadAllText(keyPath));
var realKey = new RsaSecurityKey(rsa) { KeyId = kid };

using var otherRsa = RSA.Create(3072);
var otherKey = new RsaSecurityKey(otherRsa) { KeyId = kid };
var hmacKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(64)) { KeyId = kid };
var now = DateTime.UtcNow;

Print("valid", Create(realKey, SecurityAlgorithms.RsaSha256));
Print("expired", Create(realKey, SecurityAlgorithms.RsaSha256, issuedAt: now.AddMinutes(-20), expires: now.AddMinutes(-5)));
Print("wrong-key", Create(otherKey, SecurityAlgorithms.RsaSha256));
Print("hs256", Create(hmacKey, SecurityAlgorithms.HmacSha256));
Print("alg-none", Unsigned());
Print("wrong-issuer", Create(realKey, SecurityAlgorithms.RsaSha256, issuerOverride: "someone-else"));
Print("wrong-audience", Create(realKey, SecurityAlgorithms.RsaSha256, audienceOverride: "other-api"));
Print("wrong-type", Create(realKey, SecurityAlgorithms.RsaSha256, type: "JWT"));
Print("unknown-kid", Create(new RsaSecurityKey(rsa) { KeyId = "unknown-kid" }, SecurityAlgorithms.RsaSha256));
Print("missing-sid", Create(realKey, SecurityAlgorithms.RsaSha256, withSession: false));
// Temporary setup account (TemporarySetupAccount.md): a correctly signed setup-session token without an organisation.
Print("setup-session", Create(realKey, SecurityAlgorithms.RsaSha256, withOrganization: false, setupSession: true));
return 0;

string Create(
    SecurityKey key,
    string algorithm,
    DateTime? issuedAt = null,
    DateTime? expires = null,
    string? issuerOverride = null,
    string? audienceOverride = null,
    string type = "at+jwt",
    bool withSession = true,
    bool withOrganization = true,
    bool setupSession = false)
{
    var iat = issuedAt ?? now;
    var claims = new Dictionary<string, object>
    {
        ["sub"] = sub,
        ["name"] = "Runtime Test",
        ["jti"] = Guid.NewGuid().ToString(),
    };
    if (withOrganization)
    {
        claims["org"] = org;
    }

    if (withSession)
    {
        claims["sid"] = sid;
    }

    if (setupSession)
    {
        claims["nexora_setup"] = "true";
    }

    var handler = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };
    return handler.CreateToken(new SecurityTokenDescriptor
    {
        Issuer = issuerOverride ?? issuer,
        Audience = audienceOverride ?? audience,
        IssuedAt = iat,
        NotBefore = iat,
        Expires = expires ?? iat.AddMinutes(15),
        TokenType = type,
        SigningCredentials = new SigningCredentials(key, algorithm),
        Claims = claims,
    });
}

string Unsigned()
{
    var header = JsonSerializer.Serialize(new Dictionary<string, object> { ["alg"] = "none", ["typ"] = "at+jwt", ["kid"] = kid });
    var unix = new DateTimeOffset(now).ToUnixTimeSeconds();
    var payload = JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["iss"] = issuer, ["aud"] = audience, ["sub"] = sub, ["sid"] = sid, ["org"] = org,
        ["jti"] = Guid.NewGuid().ToString(), ["iat"] = unix, ["nbf"] = unix, ["exp"] = unix + 900,
    });
    return $"{Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(header))}.{Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(payload))}.";
}

static void Print(string label, string token) => Console.WriteLine($"{label}={token}");
