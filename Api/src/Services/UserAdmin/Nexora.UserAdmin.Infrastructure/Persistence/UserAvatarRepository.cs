using Microsoft.EntityFrameworkCore;
using Nexora.UserAdmin.Application.Users;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Infrastructure.Persistence;

/// <summary>Profile pictures (<c>user_avatars</c>).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class UserAvatarRepository(UserAdminDbContext context) : IUserAvatarRepository
{
    public Task<UserAvatar?> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        context.UserAvatars.FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

    public void Add(UserAvatar avatar) => context.UserAvatars.Add(avatar);

    public void Remove(UserAvatar avatar) => context.UserAvatars.Remove(avatar);
}
