using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Accounts.V1;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Grpc;

/// <summary>
/// Phase 3 C9 (E-C9-1, DocumentManagement.md §1.2): may the caller view, attach to or remove attachments of a journal.
/// Called by the Document service with the user's token forwarded: the journal is read in the caller's data scope, the
/// journal / voucher / opening permissions decide (evaluated without a denial audit – the Document service audits the
/// refused operation). Service tokens are refused: attachments always act for a user.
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

        if (request.OwnerType != AttachmentOwners.Journal || !Guid.TryParse(request.OwnerId, out var journalId)
            || request.Action is not (AttachmentActions.View or AttachmentActions.Attach or AttachmentActions.Remove))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "owner_type must be accounts.journal, owner_id a GUID and action View, Attach or Remove."));
        }

        var facts = (await bus.InvokeAsync<JournalAccessLookup>(new GetJournalAccessFacts(journalId), context.CancellationToken)).Facts;
        if (facts is null)
        {
            return new CheckAccessReply { Allowed = false, Reason = "not_found", Message = "The journal does not exist or is outside your access." };
        }

        var reply = new CheckAccessReply { OrganizationId = facts.OrganizationId.ToString(), UnitId = facts.UnitId.ToString(), Status = facts.Status };
        var key = AttachmentAccessPolicy.RequiredKey(facts, request.Action);
        if (key is null)
        {
            reply.Reason = "status";
            reply.Message = AttachmentAccessPolicy.StatusMessage(facts, request.Action);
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
