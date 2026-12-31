using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Inventory.Application.Masters;
using Wolverine;

namespace Nexora.Inventory.Api.Grpc;

/// <summary>
/// May the caller view, attach or remove images of a design, item category or main category (InventoryMasters.md §1.9). Called by the Document
/// service with the user's token forwarded; the record is read in the caller's company. Permissions are evaluated without a denial
/// audit – the Document service answers the refusal. Service tokens are refused.
/// </summary>
[Authorize]
public sealed class DocumentOwnerGrpcService(IMessageBus bus, IPermissionEvaluator permissions) : DocumentOwner.DocumentOwnerBase
{
    public override async Task<CheckAccessReply> CheckAccess(CheckAccessRequest request, ServerCallContext context)
    {
        EnsureUser(context);
        if (!MasterImageOwners.IsKnown(request.OwnerType) || !Guid.TryParse(request.OwnerId, out var ownerId) || !MasterImageActions.IsKnown(request.Action))
        {
            throw Invalid("owner_type must be inventory.design, inventory.category or inventory.main-category, owner_id a GUID and action View, Attach or Remove.");
        }

        var found = await bus.InvokeAsync<ImageOwnersFound>(new FindImageOwners(request.OwnerType, [ownerId]), context.CancellationToken);
        if (found.CompanyId is not { } companyId || found.Ids.Count == 0)
        {
            return new CheckAccessReply { Allowed = false, Reason = "not_found", Message = "The record does not exist or is outside your access." };
        }

        // Masters belong to the company, not to a branch.
        var reply = new CheckAccessReply { OrganizationId = companyId.ToString(), UnitId = companyId.ToString() };
        if (request.Action != MasterImageActions.View && !found.CompanyActive)
        {
            reply.Reason = "status";
            reply.Message = "The company is inactive; its images can be viewed but not changed.";
            return reply;
        }

        var key = MasterImageActions.RequiredKey(request.Action);
        reply.Allowed = await IsGrantedAsync(key, context);
        if (!reply.Allowed)
        {
            reply.Reason = "forbidden";
            reply.Message = $"You need the permission {key}.";
        }

        return reply;
    }

    public override async Task<FilterViewableReply> FilterViewable(FilterViewableRequest request, ServerCallContext context)
    {
        EnsureUser(context);
        var ids = request.OwnerIds.Select(id => Guid.TryParse(id, out var parsed) ? parsed : throw Invalid("owner_ids must be GUIDs.")).ToList();
        if (!MasterImageOwners.IsKnown(request.OwnerType))
        {
            throw Invalid("owner_type must be inventory.design, inventory.category or inventory.main-category.");
        }

        var reply = new FilterViewableReply();
        if (await IsGrantedAsync(MasterImageActions.RequiredKey(MasterImageActions.View), context))
        {
            var found = await bus.InvokeAsync<ImageOwnersFound>(new FindImageOwners(request.OwnerType, ids), context.CancellationToken);
            reply.ViewableIds.AddRange(found.Ids.Select(id => id.ToString()));
        }

        return reply;
    }

    private async Task<bool> IsGrantedAsync(string key, ServerCallContext context)
    {
        var decision = await permissions.EvaluateAsync(context.GetHttpContext().User, key, context.CancellationToken);
        return decision == PermissionDecision.Unavailable
            ? throw new RpcException(new Status(StatusCode.Unavailable, "Permissions cannot be checked right now."))
            : decision == PermissionDecision.Granted;
    }

    private static void EnsureUser(ServerCallContext context)
    {
        if (ServiceIdentity.ClientId(context.GetHttpContext().User) is not null)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "DocumentOwner answers for user tokens only."));
        }
    }

    private static RpcException Invalid(string message) => new(new Status(StatusCode.InvalidArgument, message));
}
