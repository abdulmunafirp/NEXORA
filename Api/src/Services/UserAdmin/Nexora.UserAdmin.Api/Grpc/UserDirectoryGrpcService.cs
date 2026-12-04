using FluentValidation;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.UserAdmin.Application.Users;
using Wolverine;

namespace Nexora.UserAdmin.Api.Grpc;

/// <summary>
/// Phase 3 C7 (Notifications.md §1.3, §1.9; E-C7-2): recipients and contacts for the Notification service. Service tokens
/// only, with <c>admin.directory.resolve</c> in the token; a user token is refused (PermissionDenied).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class UserDirectoryGrpcService(IMessageBus bus) : UserDirectory.UserDirectoryBase
{
    public override async Task<UserIdsReply> ListRoleHolders(ListRoleHoldersRequest request, ServerCallContext context)
    {
        EnsureServiceCaller(context);
        var ids = await Run(() => bus.InvokeAsync<IReadOnlyList<Guid>>(
            new ListDirectoryRoleHolders(ParseId(request.OrganizationId, "organization_id"), ParseId(request.RoleId, "role_id")), context.CancellationToken));
        return ToReply(ids);
    }

    public override async Task<UserIdsReply> ListUsersWithPermission(ListUsersWithPermissionRequest request, ServerCallContext context)
    {
        EnsureServiceCaller(context);
        var ids = await Run(() => bus.InvokeAsync<IReadOnlyList<Guid>>(
            new ListDirectoryPermissionHolders(ParseId(request.OrganizationId, "organization_id"), request.PermissionKey), context.CancellationToken));
        return ToReply(ids);
    }

    public override async Task<ListContactsReply> ListContacts(ListContactsRequest request, ServerCallContext context)
    {
        EnsureServiceCaller(context);
        Guid? after = string.IsNullOrEmpty(request.AfterUserId) ? null : ParseId(request.AfterUserId, "after_user_id");
        var page = await Run(() => bus.InvokeAsync<DirectoryContactPage>(new ListDirectoryContacts(after, request.Limit), context.CancellationToken));
        var reply = new ListContactsReply { IsLast = page.IsLast };
        foreach (var contact in page.Contacts)
        {
            var item = new UserContact
            {
                UserId = contact.UserId.ToString(), Username = contact.Username, DisplayName = contact.DisplayName, Email = contact.Email, Active = contact.Active,
            };
            item.OrganizationIds.AddRange(contact.OrganizationIds.Select(id => id.ToString()));
            reply.Contacts.Add(item);
        }

        return reply;
    }

    private static void EnsureServiceCaller(ServerCallContext context)
    {
        if (!ServiceIdentity.EnsureServicePermission(context.GetHttpContext(), context.Method, UserDirectoryPermissions.Resolve))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "UserDirectory is available to service clients only."));
        }
    }

    private static UserIdsReply ToReply(IReadOnlyList<Guid> ids)
    {
        var reply = new UserIdsReply();
        reply.UserIds.AddRange(ids.Select(id => id.ToString()));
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
        catch (ValidationException ex)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, ex.Message));
        }
    }
}
