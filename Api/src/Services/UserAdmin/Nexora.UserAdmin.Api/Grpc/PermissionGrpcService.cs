using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.UserAdmin.Application.Authorization;

namespace Nexora.UserAdmin.Api.Grpc;

/// <summary>
/// gRPC <c>PermissionService</c> (RolePermissionManagement.md §1.5 step 2, DataAccessScopes.md §1.2): effective
/// permissions and data scopes for the evaluators of the other services. Requires an authenticated caller (the
/// forwarded user token) and answers only for that token's own user, so a caller cannot read someone else's access.
/// </summary>
[Authorize]
public sealed class PermissionGrpcService(EffectivePermissionsService permissions, DataScopeService scopes, ICurrentUser currentUser) : PermissionService.PermissionServiceBase
{
    public override async Task<GetEffectivePermissionsReply> GetEffectivePermissions(GetEffectivePermissionsRequest request, ServerCallContext context)
    {
        var (userId, organizationId) = OwnRequest(request.UserId, request.OrganizationId);
        var reply = new GetEffectivePermissionsReply();
        reply.PermissionKeys.AddRange(await permissions.GetAsync(userId, organizationId, context.CancellationToken));
        return reply;
    }

    public override async Task<GetDataScopeReply> GetDataScope(GetDataScopeRequest request, ServerCallContext context)
    {
        var (userId, organizationId) = OwnRequest(request.UserId, request.OrganizationId);
        var scope = await scopes.GetAsync(userId, organizationId, context.CancellationToken);
        var reply = new GetDataScopeReply
        {
            Granted = scope.Granted,
            AllUnits = scope.AllUnits,
            OwnOnly = scope.OwnOnly,
            AssignedOnly = scope.AssignedOnly,
            SystemAdministrator = scope.SystemAdministrator,
        };
        reply.UnitIds.AddRange(scope.UnitIds.Select(id => id.ToString("D")));
        return reply;
    }

    private (Guid UserId, Guid OrganizationId) OwnRequest(string userId, string organizationId)
    {
        if (!Guid.TryParse(userId, out var user) || !Guid.TryParse(organizationId, out var organization))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "user_id and organization_id must be GUIDs."));
        }

        if (!string.Equals(currentUser.UserId, userId, StringComparison.OrdinalIgnoreCase))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Access data can only be read for the caller's own user."));
        }

        return (user, organization);
    }
}
