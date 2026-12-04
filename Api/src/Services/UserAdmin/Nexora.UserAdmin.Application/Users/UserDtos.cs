using Nexora.Contracts.IntegrationEvents.Users;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Users;

/// <summary>One organisation assignment with the organisation's code, name and active flag.</summary>
public sealed record UserOrganizationDto(Guid OrganizationId, string Code, string Name, bool Active, bool IsDefault);

/// <summary>Row of the user list. <c>RowVersion</c> lets a row deactivate/reactivate the user without loading it first.</summary>
public sealed record UserListItemDto(
    Guid Id,
    string Username,
    string DisplayName,
    string Email,
    bool Active,
    string IdentityStatus,
    Guid? DefaultOrganizationId,
    DateTimeOffset? LastLoginAt,
    uint RowVersion);

/// <summary>A user with assignments and audit fields. <c>RowVersion</c> must be sent back on updates. Never holds credentials.</summary>
public sealed record UserDto(
    Guid Id,
    string Username,
    string Email,
    string FirstName,
    string LastName,
    string DisplayName,
    string? Phone,
    bool Active,
    string IdentityStatus,
    Guid? DefaultOrganizationId,
    bool SystemDefined,
    DateTimeOffset? DeactivatedAt,
    string? DeactivatedReason,
    DateTimeOffset? LastLoginAt,
    IReadOnlyList<UserOrganizationDto> Organizations,
    uint RowVersion,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    DateTimeOffset? ModifiedAt,
    string? ModifiedBy);

/// <summary>
/// The signed-in user's own profile (<c>GET /api/v1/me</c>). <c>ActiveOrganizationId</c> is the organisation of the
/// current session (token <c>org</c> claim).
/// </summary>
public sealed record MyProfileDto(
    Guid Id,
    string Username,
    string Email,
    string FirstName,
    string LastName,
    string DisplayName,
    string? Phone,
    Guid? ActiveOrganizationId,
    Guid? DefaultOrganizationId,
    IReadOnlyList<UserOrganizationDto> Organizations,
    uint RowVersion);

/// <summary>Builders shared by the user commands and queries.</summary>
internal static class UserMapping
{
    /// <summary>Audit snapshot: the fields compared for previous/new values (never credentials).</summary>
    public static Dictionary<string, object?> Snapshot(User user) => new()
    {
        ["username"] = user.Username,
        ["email"] = user.Email,
        ["firstName"] = user.FirstName,
        ["lastName"] = user.LastName,
        ["phone"] = user.Phone,
        ["active"] = user.Active,
        ["defaultOrganizationId"] = user.DefaultOrganizationId,
        ["deactivatedReason"] = user.DeactivatedReason,
    };

    public static List<Guid> OrganizationIds(User user) =>
        user.Organizations.Select(o => o.OrganizationId).OrderBy(id => id).ToList();

    public static UserUpdatedV1 UpdatedEvent(User user) => new(
        user.Id, user.Email, user.FirstName, user.LastName, user.DisplayName, user.DefaultOrganizationId, OrganizationIds(user));

    public static async Task<IReadOnlyList<UserOrganizationDto>> OrganizationsAsync(
        User user,
        IOrganizationLookup organizations,
        CancellationToken cancellationToken)
    {
        var result = new List<UserOrganizationDto>();
        foreach (var assignment in user.Organizations)
        {
            var unit = await organizations.FindByIdAsync(assignment.OrganizationId, cancellationToken);
            result.Add(new UserOrganizationDto(assignment.OrganizationId, unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, unit?.Active ?? false, assignment.IsDefault));
        }

        return result.OrderByDescending(o => o.IsDefault).ThenBy(o => o.Code, StringComparer.Ordinal).ToList();
    }

    public static async Task<UserDto> ToDtoAsync(User user, IOrganizationLookup organizations, CancellationToken cancellationToken) => new(
        user.Id,
        user.Username,
        user.Email,
        user.FirstName,
        user.LastName,
        user.DisplayName,
        user.Phone,
        user.Active,
        user.IdentityStatus,
        user.DefaultOrganizationId,
        user.SystemDefined,
        user.DeactivatedAt,
        user.DeactivatedReason,
        user.LastLoginAt,
        await OrganizationsAsync(user, organizations, cancellationToken),
        user.RowVersion,
        user.CreatedAt,
        user.CreatedBy,
        user.ModifiedAt,
        user.ModifiedBy);
}
