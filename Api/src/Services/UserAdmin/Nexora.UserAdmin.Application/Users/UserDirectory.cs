namespace Nexora.UserAdmin.Application.Users;

/// <summary>
/// Phase 3 C7 (Notifications.md §1.3, §1.9; E-C7-2): who receives a notification. Answered from the database (never the
/// permission cache) for service clients holding <see cref="UserDirectoryPermissions.Resolve"/>; the gRPC layer refuses
/// user tokens before these queries run.
/// </summary>
public static class UserDirectoryPermissions
{
    /// <summary>Service-client permission of <c>UserDirectory</c> (granted to <c>nexora-notification</c>).</summary>
    public const string Resolve = "admin.directory.resolve";
}

/// <summary>Active holders of an active role in the organisation, assigned to it.</summary>
public sealed record ListDirectoryRoleHolders(Guid OrganizationId, Guid RoleId);

/// <summary>Active users holding an active permission in the organisation through an active role (<c>grants_all</c> included).</summary>
public sealed record ListDirectoryPermissionHolders(Guid OrganizationId, string PermissionKey);

/// <summary>Contact page ordered by user id, after <paramref name="AfterUserId"/>.</summary>
public sealed record ListDirectoryContacts(Guid? AfterUserId, int Limit);

/// <summary>A user's contact details for the notification contacts projection.</summary>
public sealed record DirectoryContactDto(Guid UserId, string Username, string DisplayName, string Email, bool Active, IReadOnlyList<Guid> OrganizationIds);

/// <summary>A contact page; <paramref name="IsLast"/> when no further page exists.</summary>
public sealed record DirectoryContactPage(IReadOnlyList<DirectoryContactDto> Contacts, bool IsLast);

/// <summary>Database reads of the directory.</summary>
public interface IUserDirectoryReader
{
    Task<IReadOnlyList<Guid>> RoleHoldersAsync(Guid organizationId, Guid roleId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> PermissionHoldersAsync(Guid organizationId, string permissionKey, CancellationToken cancellationToken);

    Task<IReadOnlyList<DirectoryContactDto>> ContactsAsync(Guid? afterUserId, int take, CancellationToken cancellationToken);
}

public static class UserDirectoryHandler
{
    public const int MaxContactPage = 500;

    public static Task<IReadOnlyList<Guid>> Handle(ListDirectoryRoleHolders query, IUserDirectoryReader reader, CancellationToken cancellationToken) =>
        reader.RoleHoldersAsync(query.OrganizationId, query.RoleId, cancellationToken);

    public static Task<IReadOnlyList<Guid>> Handle(ListDirectoryPermissionHolders query, IUserDirectoryReader reader, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.PermissionKey) || query.PermissionKey.Length > 150)
        {
            throw new FluentValidation.ValidationException("permission_key must be 1-150 characters.");
        }

        return reader.PermissionHoldersAsync(query.OrganizationId, query.PermissionKey.Trim(), cancellationToken);
    }

    public static async Task<DirectoryContactPage> Handle(ListDirectoryContacts query, IUserDirectoryReader reader, CancellationToken cancellationToken)
    {
        if (query.Limit is < 1 or > MaxContactPage)
        {
            throw new FluentValidation.ValidationException($"limit must be between 1 and {MaxContactPage}.");
        }

        // One extra row tells whether another page exists.
        var rows = await reader.ContactsAsync(query.AfterUserId, query.Limit + 1, cancellationToken);
        return new DirectoryContactPage(rows.Take(query.Limit).ToList(), rows.Count <= query.Limit);
    }
}
