using Microsoft.EntityFrameworkCore;
using Nexora.Identity.Application;
using Nexora.Identity.Domain.LoginHistory;
using Nexora.Identity.Domain.Passwords;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;

namespace Nexora.Identity.Infrastructure.Persistence;

/// <summary>EF Core implementation of <see cref="IIdentityStore"/>. Changes are saved by the outbox unit of work.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class IdentityStore(IdentityDbContext context) : IIdentityStore
{
    public Task<IdentityUser?> FindUserByUsernameAsync(string normalisedUsername, CancellationToken cancellationToken) =>
        context.Users.FirstOrDefaultAsync(u => u.Username == normalisedUsername, cancellationToken);

    public Task<IdentityUser?> GetUserAsync(Guid userId, CancellationToken cancellationToken) =>
        context.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

    public Task<UserCredential?> GetCredentialAsync(Guid userId, CancellationToken cancellationToken) =>
        context.Credentials.FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<PasswordHistoryEntry>> GetPasswordHistoryAsync(Guid userId, CancellationToken cancellationToken) =>
        await context.PasswordHistory.Where(h => h.UserId == userId).OrderByDescending(h => h.CreatedAt).ThenByDescending(h => h.Id).ToListAsync(cancellationToken);

    public Task<RefreshToken?> FindRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken) =>
        context.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

    public Task<UserSession?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken) =>
        context.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);

    public async Task<IReadOnlyList<UserSession>> GetUnrevokedSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
        await context.Sessions.Where(s => s.UserId == userId && s.RevokedAt == null).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RefreshToken>> GetUnrevokedTokensAsync(Guid sessionId, CancellationToken cancellationToken) =>
        await context.RefreshTokens.Where(t => t.SessionId == sessionId && t.RevokedAt == null).ToListAsync(cancellationToken);

    public void Add(IdentityUser user) => context.Users.Add(user);

    public void Remove(IdentityUser user) => context.Users.Remove(user);

    public void Add(UserCredential credential) => context.Credentials.Add(credential);

    public void Add(PasswordHistoryEntry entry) => context.PasswordHistory.Add(entry);

    public void Remove(PasswordHistoryEntry entry) => context.PasswordHistory.Remove(entry);

    public void Add(UserSession session) => context.Sessions.Add(session);

    public void Add(RefreshToken token) => context.RefreshTokens.Add(token);

    public void Add(LoginAttempt attempt) => context.LoginAttempts.Add(attempt);

    public async Task<IReadOnlyList<IdentityUser>> FindUsersByEmailAsync(string normalisedEmail, CancellationToken cancellationToken) =>
        await context.Users.Where(u => u.Email == normalisedEmail).Take(2).ToListAsync(cancellationToken);

    public Task<bool> AnyUserWithoutEmailAsync(CancellationToken cancellationToken) =>
        context.Users.AnyAsync(u => u.Email == null, cancellationToken);

    public Task<int> CountResetTokensSinceAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken) =>
        context.PasswordResetTokens.CountAsync(t => t.UserId == userId && t.CreatedAt >= since, cancellationToken);

    public async Task<IReadOnlyList<PasswordResetToken>> GetOpenResetTokensAsync(Guid userId, CancellationToken cancellationToken) =>
        await context.PasswordResetTokens.Where(t => t.UserId == userId && t.UsedAt == null && t.InvalidatedAt == null).ToListAsync(cancellationToken);

    public Task<PasswordResetToken?> FindResetTokenAsync(string tokenHash, CancellationToken cancellationToken) =>
        context.PasswordResetTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

    public async Task<bool> ClaimResetTokenAsync(Guid tokenId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await context.PasswordResetTokens
            .Where(t => t.Id == tokenId && t.UsedAt == null && t.InvalidatedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), cancellationToken) == 1;

    public void Add(PasswordResetToken token) => context.PasswordResetTokens.Add(token);
    public void DiscardChanges() => context.ChangeTracker.Clear();
}
