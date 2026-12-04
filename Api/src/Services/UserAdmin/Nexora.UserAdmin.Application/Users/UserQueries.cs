using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Users;

/// <summary>
/// Filters and order shared by the user list and the user export (query parameters of both endpoints).
/// </summary>
/// <param name="Search">Table search: part of the username, display name or email.</param>
/// <param name="Active">Only active (<c>true</c>) or inactive (<c>false</c>) users; null for both.</param>
/// <param name="OrganizationId">Only users assigned to this organisation.</param>
/// <param name="Username">Column search on the username.</param>
/// <param name="DisplayName">Column search on the display name.</param>
/// <param name="Email">Column search on the email.</param>
/// <param name="IdentityStatus"><c>Pending</c> or <c>Provisioned</c>.</param>
/// <param name="SortBy">One of <see cref="UserSortFields"/> (default: username).</param>
/// <param name="SortDirection"><c>asc</c> (default) or <c>desc</c>.</param>
public sealed record UserListCriteria(
    string? Search = null,
    bool? Active = null,
    Guid? OrganizationId = null,
    string? Username = null,
    string? DisplayName = null,
    string? Email = null,
    string? IdentityStatus = null,
    string? SortBy = null,
    string? SortDirection = null)
{
    /// <summary>The repository search for one page (or, for an export, page 1 with the export cap as size).</summary>
    public UserSearch ToSearch(int pageNumber, int pageSize) => new(
        Search?.Trim(), Active, OrganizationId, Username, DisplayName, Email, IdentityStatus,
        SortBy, SortDirections.IsDescending(SortDirection, defaultDescending: false), pageNumber, pageSize);

    /// <summary>The filters as audit metadata (no personal data beyond what the caller typed).</summary>
    public Dictionary<string, object?> ToMetadata() => new()
    {
        ["search"] = Search,
        ["active"] = Active,
        ["organizationId"] = OrganizationId,
        ["username"] = Username,
        ["displayName"] = DisplayName,
        ["email"] = Email,
        ["identityStatus"] = IdentityStatus,
        ["sortBy"] = SortBy,
        ["sortDirection"] = SortDirection,
    };
}

/// <summary>Paged user search (UserManagement.md §1.1 step 4).</summary>
public sealed record SearchUsers(UserListCriteria Criteria, int PageNumber, int PageSize);

/// <summary>All users matching the criteria, up to <c>Export:MaxRows</c>; audited (<c>admin.user.exported</c>).</summary>
public sealed record ExportUsers(UserListCriteria Criteria);

/// <summary>One user with assignments.</summary>
public sealed record GetUser(Guid Id);

/// <summary>The organisation assignments of a user.</summary>
public sealed record GetUserOrganizations(Guid Id);

/// <summary>The signed-in user's own profile.</summary>
public sealed record GetMyProfile;

public sealed class UserListCriteriaValidator : AbstractValidator<UserListCriteria>
{
    public UserListCriteriaValidator()
    {
        RuleFor(c => c.Search).ValidSearchText();
        RuleFor(c => c.Username).ValidSearchText();
        RuleFor(c => c.DisplayName).ValidSearchText();
        RuleFor(c => c.Email).ValidSearchText();
        RuleFor(c => c.IdentityStatus).Must(s => s is null or IdentityStatus.Pending or IdentityStatus.Provisioned)
            .WithErrorCode("user.identity_status_invalid").WithMessage("Identity status must be Pending or Provisioned.");
        RuleFor(c => c.SortBy).ValidSortBy(UserSortFields.All);
        RuleFor(c => c.SortDirection).ValidSortDirection();
    }
}

public sealed class SearchUsersValidator : AbstractValidator<SearchUsers>
{
    public SearchUsersValidator()
    {
        RuleFor(q => q.Criteria).NotNull().SetValidator(new UserListCriteriaValidator());
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed class ExportUsersValidator : AbstractValidator<ExportUsers>
{
    public ExportUsersValidator()
    {
        RuleFor(q => q.Criteria).NotNull().SetValidator(new UserListCriteriaValidator());
    }
}

public static class SearchUsersHandler
{
    public static Task<PagedResult<UserListItemDto>> Handle(SearchUsers query, IUserRepository users, CancellationToken cancellationToken) =>
        users.SearchAsync(query.Criteria.ToSearch(query.PageNumber, query.PageSize), cancellationToken);
}

/// <summary>Export of the user list (DT-2/DT-3). The export itself is audited in the same unit of work.</summary>
public static class ExportUsersHandler
{
    public static async Task<ExportResult<UserListItemDto>> Handle(
        ExportUsers query,
        IUserRepository users,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        var maxRows = options.Value.MaxRows;
        var page = await users.SearchAsync(query.Criteria.ToSearch(PagingLimits.MinPageNumber, maxRows), cancellationToken);
        var result = ExportResult<UserListItemDto>.FromPage(page, maxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.UserAdministration, "admin.user.exported", "User", result, query.Criteria.ToMetadata()), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

public static class GetUserHandler
{
    public static async Task<UserDto> Handle(GetUser query, IUserRepository users, IOrganizationLookup organizations, CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(query.Id, cancellationToken) ?? throw new NotFoundException("User", query.Id);
        return await UserMapping.ToDtoAsync(user, organizations, cancellationToken);
    }
}

public static class GetUserOrganizationsHandler
{
    public static async Task<IReadOnlyList<UserOrganizationDto>> Handle(GetUserOrganizations query, IUserRepository users, IOrganizationLookup organizations, CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(query.Id, cancellationToken) ?? throw new NotFoundException("User", query.Id);
        return await UserMapping.OrganizationsAsync(user, organizations, cancellationToken);
    }
}

public static class GetMyProfileHandler
{
    public static async Task<MyProfileDto> Handle(GetMyProfile query, IUserRepository users, IOrganizationLookup organizations, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var user = await MyProfileQueries.RequireCurrentUserAsync(users, currentUser, cancellationToken);
        return await MyProfileQueries.ToProfileAsync(user, currentUser, organizations, cancellationToken);
    }
}

/// <summary>Helpers for the <c>/api/v1/me</c> endpoints.</summary>
public static class MyProfileQueries
{
    /// <summary>The user of the access token (<c>sub</c>), or 404 when it does not exist here.</summary>
    public static async Task<User> RequireCurrentUserAsync(IUserRepository users, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(currentUser.UserId, out var userId))
        {
            throw new NotFoundException("The signed-in user has no profile.");
        }

        return await users.GetAsync(userId, cancellationToken) ?? throw new NotFoundException("The signed-in user has no profile.");
    }

    public static async Task<MyProfileDto> ToProfileAsync(User user, ICurrentUser currentUser, IOrganizationLookup organizations, CancellationToken cancellationToken) => new(
        user.Id,
        user.Username,
        user.Email,
        user.FirstName,
        user.LastName,
        user.DisplayName,
        user.Phone,
        currentUser.OrganizationId,
        user.DefaultOrganizationId,
        await UserMapping.OrganizationsAsync(user, organizations, cancellationToken),
        user.RowVersion);
}
