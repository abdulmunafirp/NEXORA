using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Users;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Infrastructure.Persistence;

/// <summary>User module persistence; answers <see cref="IOrganizationAssignmentCheck"/> for the organisation module.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class UserRepository(UserAdminDbContext context) : IUserRepository, IOrganizationAssignmentCheck
{
    public Task<User?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.Users.Include(u => u.Organizations).FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<bool> UsernameExistsAsync(string username, CancellationToken cancellationToken) =>
        context.Users.AnyAsync(u => u.Username == username.ToLower(), cancellationToken);

    public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken, Guid? exceptUserId = null) =>
        context.Users.AnyAsync(u => u.Email.ToLower() == email.ToLower() && (exceptUserId == null || u.Id != exceptUserId), cancellationToken);

    public Task<bool> BootstrapUserExistsAsync(CancellationToken cancellationToken) =>
        context.Users.AnyAsync(u => u.SystemDefined, cancellationToken);

    public Task<User?> GetBootstrapUserAsync(CancellationToken cancellationToken) =>
        context.Users.Include(u => u.Organizations).FirstOrDefaultAsync(u => u.SystemDefined, cancellationToken);

    public Task<bool> IsAssignedAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken) =>
        context.Users.AnyAsync(
            u => u.Id == userId && u.Active && u.Organizations.Any(o => o.OrganizationId == organizationId),
            cancellationToken);

    public async Task<IReadOnlyList<User>> ListPendingIdentityAsync(int limit, CancellationToken cancellationToken) =>
        await context.Users
            .Include(u => u.Organizations)
            .Where(u => u.Active && u.IdentityStatus == IdentityStatus.Pending)
            .OrderBy(u => u.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    /// <summary>Sortable columns of the user list (whitelist, <see cref="UserSortFields"/>).</summary>
    private static readonly SortMap<User> UserSort = new SortMap<User>()
        .Add(UserSortFields.Username, u => u.Username)
        .Add(UserSortFields.DisplayName, u => u.DisplayName)
        .Add(UserSortFields.Email, u => u.Email)
        .Add(UserSortFields.Active, u => u.Active)
        .Add(UserSortFields.IdentityStatus, u => u.IdentityStatus)
        .Add(UserSortFields.LastLoginAt, u => u.LastLoginAt);

    public async Task<PagedResult<UserListItemDto>> SearchAsync(UserSearch search, CancellationToken cancellationToken)
    {
        // Filters and ordering are applied to the entity before the projection (EF cannot translate them on a record).
        var users = Filter(context.Users.AsNoTracking(), search);
        var total = await users.LongCountAsync(cancellationToken);
        var items = await UserSort.Apply(users, search.SortBy, UserSortFields.Username, search.Descending)
            .ThenBy(u => u.Id)
            .Skip(PagingLimits.Skip(search.PageNumber, search.PageSize))
            .Take(search.PageSize)
            .Select(u => new UserListItemDto(u.Id, u.Username, u.DisplayName, u.Email, u.Active, u.IdentityStatus, u.DefaultOrganizationId, u.LastLoginAt, u.RowVersion))
            .ToListAsync(cancellationToken);
        return new PagedResult<UserListItemDto>(items, search.PageNumber, search.PageSize, total);
    }

    private static IQueryable<User> Filter(IQueryable<User> users, UserSearch search)
    {
        if (SearchPatterns.Contains(search.Text) is { } text)
        {
            users = users.Where(u => EF.Functions.ILike(u.Username, text) || EF.Functions.ILike(u.DisplayName, text) || EF.Functions.ILike(u.Email, text));
        }

        if (SearchPatterns.Contains(search.Username) is { } username)
        {
            users = users.Where(u => EF.Functions.ILike(u.Username, username));
        }

        if (SearchPatterns.Contains(search.DisplayName) is { } displayName)
        {
            users = users.Where(u => EF.Functions.ILike(u.DisplayName, displayName));
        }

        if (SearchPatterns.Contains(search.Email) is { } email)
        {
            users = users.Where(u => EF.Functions.ILike(u.Email, email));
        }

        if (search.Active is { } active)
        {
            users = users.Where(u => u.Active == active);
        }

        if (!string.IsNullOrEmpty(search.IdentityStatus))
        {
            users = users.Where(u => u.IdentityStatus == search.IdentityStatus);
        }

        return search.OrganizationId is { } organizationId
            ? users.Where(u => u.Organizations.Any(o => o.OrganizationId == organizationId))
            : users;
    }

    public async Task<IReadOnlyList<(Guid Id, string Username, string DisplayName)>> ListDirectoryAsync(int skip, int take, CancellationToken cancellationToken) =>
        (await context.Users.AsNoTracking()
            .OrderBy(u => u.Id)
            .Skip(skip)
            .Take(take)
            .Select(u => new { u.Id, u.Username, u.DisplayName })
            .ToListAsync(cancellationToken))
        .Select(u => (u.Id, u.Username, u.DisplayName))
        .ToList();

    public void Add(User user) => context.Users.Add(user);

    public void ExpectVersion(User user, uint rowVersion) =>
        context.Entry(user).Property(nameof(User.RowVersion)).OriginalValue = rowVersion;

    public void Touch(User user) =>
        context.Entry(user).Property(nameof(User.DefaultOrganizationId)).IsModified = true;

    public Task<bool> HasActiveUserAssignmentsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.UserOrganizations.AnyAsync(
            o => o.OrganizationId == organizationId && context.Users.Any(u => u.Id == o.UserId && u.Active),
            cancellationToken);
}
