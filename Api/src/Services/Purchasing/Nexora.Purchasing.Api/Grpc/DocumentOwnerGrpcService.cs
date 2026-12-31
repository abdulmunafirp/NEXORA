using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Application.Bills;
using Wolverine;

namespace Nexora.Purchasing.Api.Grpc;

/// <summary>
/// C5 (Y15, SupplierBills.md §1.6): may the caller view, attach to or remove attachments of a supplier bill. Called by the
/// Document service with the user's token forwarded: the bill is read in the caller's branch scope and the action and status pick
/// the permission (evaluated without a denial audit – the Document service audits the refused operation). Service tokens are
/// refused: attachments always act for a user.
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

        if (request.OwnerType != PurchasingAttachmentOwners.Bill || !Guid.TryParse(request.OwnerId, out var billId) || !BillAttachmentActions.IsKnown(request.Action))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "owner_type must be purchasing.bill, owner_id a GUID and action View, Attach or Remove."));
        }

        var facts = (await bus.InvokeAsync<BillAccessLookup>(new GetBillAccessFacts(billId), context.CancellationToken)).Facts;
        if (facts is null)
        {
            return new CheckAccessReply { Allowed = false, Reason = "not_found", Message = "The supplier bill does not exist or is outside your access." };
        }

        var reply = new CheckAccessReply { OrganizationId = facts.OrganizationId.ToString(), UnitId = facts.UnitId.ToString(), Status = facts.Status };
        var key = BillAttachmentPolicy.RequiredKey(facts.Status, request.Action);
        if (key is null)
        {
            reply.Reason = "status";
            reply.Message = BillAttachmentPolicy.StatusMessage(facts.Status, request.Action);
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
