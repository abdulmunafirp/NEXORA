using Nexora.BuildingBlocks.Application.Paging;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Users;

/// <summary>Permission keys of the user module (UserManagement.md §1.6).</summary>
public static class UserPermissions
{
    public const string View = "admin.user.view";
    public const string Create = "admin.user.create";
    public const string Edit = "admin.user.edit";
    public const string Deactivate = "admin.user.deactivate";
    public const string ResetPassword = "admin.user.reset-password";
    public const string Export = "admin.user.export";

    public static IReadOnlyList<string> All { get; } = [View, Create, Edit, Deactivate, ResetPassword, Export];
}

/// <summary>Sortable fields of the user list (<c>sortBy</c>); the default is <see cref="Username"/> ascending.</summary>
public static class UserSortFields
{
    public const string Username = "username";
    public const string DisplayName = "displayName";
    public const string Email = "email";
    public const string Active = "active";
    public const string IdentityStatus = "identityStatus";
    public const string LastLoginAt = "lastLoginAt";

    public static IReadOnlyList<string> All { get; } = [Username, DisplayName, Email, Active, IdentityStatus, LastLoginAt];
}

/// <summary>Search filters and order for users.</summary>
/// <param name="Text">Part of the username, display name or email (case-insensitive).</param>
/// <param name="Active">Only active (<c>true</c>) or inactive (<c>false</c>) users; null for both.</param>
/// <param name="OrganizationId">Only users assigned to this organisation.</param>
/// <param name="Username">Column search: part of the username.</param>
/// <param name="DisplayName">Column search: part of the display name.</param>
/// <param name="Email">Column search: part of the email.</param>
/// <param name="IdentityStatus"><c>Pending</c> or <c>Provisioned</c>.</param>
/// <param name="SortBy">One of <see cref="UserSortFields"/>, or null for the default order.</param>
/// <param name="Descending">Sort direction.</param>
/// <param name="PageNumber">Page number, starting at 1.</param>
/// <param name="PageSize">Users per page (1–100 for the list; the export cap for exports).</param>
public sealed record UserSearch(
    string? Text,
    bool? Active,
    Guid? OrganizationId,
    string? Username,
    string? DisplayName,
    string? Email,
    string? IdentityStatus,
    string? SortBy,
    bool Descending,
    int PageNumber,
    int PageSize);

/// <summary>Persistence of the user module.</summary>
public interface IUserRepository
{
    Task<User?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> UsernameExistsAsync(string username, CancellationToken cancellationToken);

    /// <summary>Whether another user (not <paramref name="exceptUserId"/>) has this email, ignoring case.</summary>
    Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken, Guid? exceptUserId = null);

    Task<bool> BootstrapUserExistsAsync(CancellationToken cancellationToken);

    /// <summary>The seeded initial administrator (with assignments), or null.</summary>
    Task<User?> GetBootstrapUserAsync(CancellationToken cancellationToken);

    /// <summary>Whether the user is active and assigned to the organisation.</summary>
    Task<bool> IsAssignedAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Active users whose identity has not been provisioned yet, oldest first (at most <paramref name="limit"/>).</summary>
    Task<IReadOnlyList<User>> ListPendingIdentityAsync(int limit, CancellationToken cancellationToken);

    Task<PagedResult<UserListItemDto>> SearchAsync(UserSearch search, CancellationToken cancellationToken);

    /// <summary>Id, username and display name of every user (active and inactive), ordered by id, one page at a time.</summary>
    Task<IReadOnlyList<(Guid Id, string Username, string DisplayName)>> ListDirectoryAsync(int skip, int take, CancellationToken cancellationToken);

    void Add(User user);

    /// <summary>Sets the row version the client last saw; saving fails with 409 when the row changed since.</summary>
    void ExpectVersion(User user, uint rowVersion);

    /// <summary>
    /// Marks the user row as changed when only its assignments changed, so the save still checks and bumps the row
    /// version (concurrent edits of the assignments are detected).
    /// </summary>
    void Touch(User user);
}
