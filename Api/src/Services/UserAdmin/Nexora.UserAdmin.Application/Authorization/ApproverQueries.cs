using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>Whether a user holds a role in an organisation now (ApprovalWorkflow.md §1.4, decision check).</summary>
public sealed record ApproverHoldsRole(Guid UserId, Guid RoleId, Guid OrganizationId);

/// <summary>Active roles of a user in an organisation ("My approvals").</summary>
public sealed record ApproverUserRoles(Guid UserId, Guid OrganizationId);

/// <summary>Active holders of a role in an organisation (rules screen warning, approver names).</summary>
public sealed record ApproverRoleHolders(Guid RoleId, Guid OrganizationId);

/// <summary>Active roles offered as approver roles (rules screen role picker).</summary>
public sealed record ApproverRoles(Guid OrganizationId);

/// <summary>Display names of users of an organisation (submitters in My approvals).</summary>
public sealed record ApproverUserNames(IReadOnlyList<Guid> UserIds, Guid OrganizationId);

/// <summary>A user holding a role.</summary>
public sealed record ApproverRoleHolderDto(Guid UserId, string DisplayName);

/// <summary>A role offered as approver role.</summary>
public sealed record ApproverRoleDto(Guid Id, string Code, string Name);

/// <summary>
/// Role facts for the Workflow service, always from the database (never the permission cache) so a decision sees the
/// current role membership. Answers only for the caller's active organisation (the caller's token is forwarded, no
/// service identity exists).
/// </summary>
public static class ApproverQueryHandler
{
    public static async Task<bool> Handle(ApproverHoldsRole query, IAuthorizationRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        EnsureOwnOrganization(query.OrganizationId, currentUser);
        return (await repository.ListActiveRoleIdsAsync(query.UserId, query.OrganizationId, cancellationToken)).Contains(query.RoleId);
    }

    public static async Task<IReadOnlyList<Guid>> Handle(ApproverUserRoles query, IAuthorizationRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        EnsureOwnOrganization(query.OrganizationId, currentUser);
        return await repository.ListActiveRoleIdsAsync(query.UserId, query.OrganizationId, cancellationToken);
    }

    public static async Task<IReadOnlyList<ApproverRoleHolderDto>> Handle(ApproverRoleHolders query, IAuthorizationRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        EnsureOwnOrganization(query.OrganizationId, currentUser);
        var holders = await repository.ListActiveRoleHoldersAsync(query.RoleId, query.OrganizationId, cancellationToken);
        return holders.Select(h => new ApproverRoleHolderDto(h.UserId, h.DisplayName)).ToList();
    }

    public static async Task<IReadOnlyList<ApproverRoleDto>> Handle(ApproverRoles query, IAuthorizationRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        EnsureOwnOrganization(query.OrganizationId, currentUser);
        return (await repository.ListRolesAsync(cancellationToken))
            .Where(r => r.Active)
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => new ApproverRoleDto(r.Id, r.Code, r.Name))
            .ToList();
    }

    public static async Task<IReadOnlyList<ApproverRoleHolderDto>> Handle(ApproverUserNames query, IAuthorizationRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        EnsureOwnOrganization(query.OrganizationId, currentUser);
        var ids = query.UserIds.Distinct().Take(500).ToList();
        return (await repository.ListUserNamesAsync(ids, query.OrganizationId, cancellationToken)).Select(u => new ApproverRoleHolderDto(u.UserId, u.DisplayName)).ToList();
    }

    private static void EnsureOwnOrganization(Guid organizationId, ICurrentUser currentUser)
    {
        if (currentUser.OrganizationId != organizationId)
        {
            throw new ForbiddenAccessException("Role facts are answered only for the caller's active organisation.");
        }
    }
}
