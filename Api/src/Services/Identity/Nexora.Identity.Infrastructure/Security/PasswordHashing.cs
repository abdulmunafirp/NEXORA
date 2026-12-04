using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Nexora.Identity.Application;
using IdentityOptions = Nexora.Identity.Application.IdentityOptions;

namespace Nexora.Identity.Infrastructure.Security;

/// <summary>
/// <see cref="IPasswordHashing"/> over ASP.NET Core <see cref="PasswordHasher{TUser}"/> V3 (PBKDF2-HMAC-SHA512,
/// 128-bit salt, <c>Identity:PasswordHashIterations</c>). Only the hasher is used (Q12): no Identity stores,
/// <c>UserManager</c> or cookie authentication.
/// </summary>
public sealed class PasswordHashing : IPasswordHashing
{
    private readonly PasswordHasher<HashSubject> _hasher;
    private readonly string _dummyHash;

    public PasswordHashing(IOptions<IdentityOptions> options)
    {
        var iterations = options.Value.PasswordHashIterations;
        if (iterations < 100_000)
        {
            throw new InvalidOperationException("Identity:PasswordHashIterations must be at least 100 000.");
        }

        _hasher = new PasswordHasher<HashSubject>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
            IterationCount = iterations,
        }));

        // A real hash of a random value, so verifying against it costs exactly as much as a real verification.
        _dummyHash = _hasher.HashPassword(new HashSubject(Guid.Empty), Guid.NewGuid().ToString("N"));
    }

    public string Hash(Guid userId, string password) => _hasher.HashPassword(new HashSubject(userId), password);

    public PasswordCheck Verify(Guid userId, string passwordHash, string password) =>
        _hasher.VerifyHashedPassword(new HashSubject(userId), passwordHash, password) switch
        {
            PasswordVerificationResult.Success => PasswordCheck.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordCheck.SuccessRehashNeeded,
            _ => PasswordCheck.Failed,
        };

    public void VerifyDummy(string password) =>
        _hasher.VerifyHashedPassword(new HashSubject(Guid.Empty), _dummyHash, password ?? string.Empty);

    /// <summary>The hasher's user type; V3 hashing does not read it.</summary>
    /// <param name="UserId">User the hash belongs to.</param>
    public sealed record HashSubject(Guid UserId);
}
