using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Sales.Application;
using Nexora.Sales.Application.Orders;
using Wolverine;

namespace Nexora.Sales.Api.Grpc;

/// <summary>
/// C8a (L15, SalesOrders.md §2.4): may the caller view, attach or remove design photos of a sales order line. Called by the Document
/// service with the user's token forwarded: the line's order is read in the caller's branch scope and the action and status pick the
/// permission (evaluated without a denial audit – the Document service audits the refused operation). Service tokens are refused.
/// </summary>
[Authorize]
public sealed class DocumentOwnerGrpcService(IMessageBus bus, IPermissionEvaluator permissions) : DocumentOwner.DocumentOwnerBase
{
    public override async Task<CheckAccessReply> CheckAccess(CheckAccessRequest request, ServerCallContext context)
    {
        var http = context.GetHttpContext();
        if (ServiceIdentity.ClientId(http.User) is not null)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "DocumentOwner answers for user tokens only."));
        }

        if (request.OwnerType != SalesAttachmentOwners.OrderLine || !Guid.TryParse(request.OwnerId, out var lineId) || !PhotoActions.IsKnown(request.Action))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "owner_type must be sales.order-line, owner_id a GUID and action View, Attach or Remove."));
        }

        var facts = (await bus.InvokeAsync<OrderLineAccessLookup>(new GetOrderLineAccessFacts(lineId), context.CancellationToken)).Facts;
        if (facts is null)
        {
            return new CheckAccessReply { Allowed = false, Reason = "not_found", Message = "The order line does not exist or is outside your access." };
        }

        var reply = new CheckAccessReply { OrganizationId = facts.OrganizationId.ToString(), UnitId = facts.UnitId.ToString(), Status = facts.Status };
        var key = PhotoPolicy.RequiredKey(facts.Status, request.Action);
        if (key is null)
        {
            reply.Reason = "status";
            reply.Message = PhotoPolicy.StatusMessage(facts.Status);
            return reply;
        }

        var decision = await permissions.EvaluateAsync(http.User, key, context.CancellationToken);
        if (decision == PermissionDecision.Unavailable)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, "Permissions cannot be checked right now."));
        }

        reply.Allowed = decision == PermissionDecision.Granted;
        if (!reply.Allowed)
        {
            reply.Reason = "forbidden";
            reply.Message = $"You need the permission {key}.";
        }

        return reply;
    }
}
