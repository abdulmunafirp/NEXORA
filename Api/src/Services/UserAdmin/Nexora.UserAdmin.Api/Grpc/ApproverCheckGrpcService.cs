using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.Protos.Workflow.V1;
using Nexora.UserAdmin.Application.Authorization;
using Wolverine;

namespace Nexora.UserAdmin.Api.Grpc;

/// <summary>
/// gRPC <c>ApproverCheck</c> for the Workflow service (ApprovalWorkflow.md §1.4). Requires an authenticated caller (the
/// forwarded user token); answers only for the token's organisation, from the database (never the permission cache).
/// </summary>
[Authorize]
public sealed class ApproverCheckGrpcService(IMessageBus bus) : ApproverCheck.ApproverCheckBase
{
    public override async Task<HoldsRoleReply> HoldsRole(HoldsRoleRequest request, ServerCallContext context)
    {
        var query = new ApproverHoldsRole(ParseId(request.UserId, "user_id"), ParseId(request.RoleId, "role_id"), ParseId(request.OrganizationId, "organization_id"));
        return new HoldsRoleReply { Holds = await Run(() => bus.InvokeAsync<bool>(query, context.CancellationToken)) };
    }

    public override async Task<GetUserRolesReply> GetUserRoles(GetUserRolesRequest request, ServerCallContext context)
    {
        var query = new ApproverUserRoles(ParseId(request.UserId, "user_id"), ParseId(request.OrganizationId, "organization_id"));
        var roleIds = await Run(() => bus.InvokeAsync<IReadOnlyList<Guid>>(query, context.CancellationToken));
        var reply = new GetUserRolesReply();
        reply.RoleIds.AddRange(roleIds.Select(id => id.ToString()));
        return reply;
    }

    public override async Task<GetRoleHoldersReply> GetRoleHolders(GetRoleHoldersRequest request, ServerCallContext context)
    {
        var query = new ApproverRoleHolders(ParseId(request.RoleId, "role_id"), ParseId(request.OrganizationId, "organization_id"));
        var holders = await Run(() => bus.InvokeAsync<IReadOnlyList<ApproverRoleHolderDto>>(query, context.CancellationToken));
        var reply = new GetRoleHoldersReply();
        reply.Holders.AddRange(holders.Select(h => new RoleHolder { UserId = h.UserId.ToString(), DisplayName = h.DisplayName }));
        return reply;
    }

    public override async Task<ListRolesReply> ListRoles(ListRolesRequest request, ServerCallContext context)
    {
        var query = new ApproverRoles(ParseId(request.OrganizationId, "organization_id"));
        var roles = await Run(() => bus.InvokeAsync<IReadOnlyList<ApproverRoleDto>>(query, context.CancellationToken));
        var reply = new ListRolesReply();
        reply.Roles.AddRange(roles.Select(r => new ApproverRole { Id = r.Id.ToString(), Code = r.Code, Name = r.Name }));
        return reply;
    }

    public override async Task<GetUserNamesReply> GetUserNames(GetUserNamesRequest request, ServerCallContext context)
    {
        var query = new ApproverUserNames(request.UserIds.Select(id => ParseId(id, "user_ids")).ToList(), ParseId(request.OrganizationId, "organization_id"));
        var users = await Run(() => bus.InvokeAsync<IReadOnlyList<ApproverRoleHolderDto>>(query, context.CancellationToken));
        var reply = new GetUserNamesReply();
        reply.Users.AddRange(users.Select(u => new UserName { UserId = u.UserId.ToString(), DisplayName = u.DisplayName }));
        return reply;
    }

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a non-empty GUID."));

    private static async Task<T> Run<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (ForbiddenAccessException ex)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, ex.Message));
        }
    }
}
