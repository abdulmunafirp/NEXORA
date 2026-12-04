using Microsoft.EntityFrameworkCore;
using Nexora.Audit.Application.Users;
using Nexora.Audit.Domain.AuditRecords;

namespace Nexora.Audit.Infrastructure.Persistence;

/// <summary>
/// <see cref="IUserDirectory"/> on <c>audit.user_directory</c>. Writes are single parameterised upserts, so redelivered
/// or reordered events are harmless: a row only changes when the event is not older than what is stored.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class UserDirectoryStore(AuditDbContext context) : IUserDirectory
{
    public async Task UpsertAsync(Guid userId, string? username, string displayName, DateTimeOffset occurredAt, CancellationToken cancellationToken)
    {
        var key = AuditUser.KeyOf(userId);
        var name = Limit(displayName, AuditUser.DisplayNameMaxLength);
        if (username is null)
        {
            await context.Database.ExecuteSqlAsync(
                $"UPDATE audit.user_directory SET display_name = {name}, updated_at = {occurredAt} WHERE user_id = {key} AND updated_at <= {occurredAt}",
                cancellationToken);
            return;
        }

        var login = Limit(username, AuditUser.UsernameMaxLength);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO audit.user_directory (user_id, username, display_name, updated_at) VALUES ({key}, {login}, {name}, {occurredAt})
            ON CONFLICT (user_id) DO UPDATE SET username = EXCLUDED.username, display_name = EXCLUDED.display_name, updated_at = EXCLUDED.updated_at
            WHERE audit.user_directory.updated_at <= EXCLUDED.updated_at
            """,
            cancellationToken);
    }

    public async Task<bool> IsEmptyAsync(CancellationToken cancellationToken) =>
        !await context.UserDirectory.AnyAsync(cancellationToken);

    public async Task<(string Username, string DisplayName)?> FindAsync(string userId, CancellationToken cancellationToken)
    {
        var user = await context.UserDirectory.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId, cancellationToken);
        return user is null ? null : (user.Username, user.DisplayName);
    }

    private static string Limit(string value, int max) => value.Length <= max ? value : value[..max];
}
