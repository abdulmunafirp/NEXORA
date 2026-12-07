namespace Nexora.BuildingBlocks.Security;

/// <summary>
/// Claim names used in NEXORA access tokens issued by the Identity Service (IdentityAndAuthentication.md §1.3).
/// Standard JWT names are used. Roles and permissions are deliberately not carried in tokens (Q13); they are resolved
/// at request time.
/// </summary>
public static class NexoraClaimTypes
{
    /// <summary>User identifier (User Administration user id).</summary>
    public const string Subject = "sub";

    /// <summary>Active organisation identifier of the session.</summary>
    public const string Organization = "org";

    /// <summary>Login session identifier.</summary>
    public const string Session = "sid";

    /// <summary>Display name.</summary>
    public const string Name = "name";

    /// <summary>Unique token identifier.</summary>
    public const string TokenId = "jti";

    /// <summary>
    /// Present (value <c>true</c>) only in tokens of the temporary first-time setup account's setup session
    /// (TemporarySetupAccount.md). Such tokens carry no <see cref="Organization"/>, so every permission check denies
    /// them; only the setup endpoints accept them.
    /// </summary>
    public const string SetupSession = "nexora_setup";
}
