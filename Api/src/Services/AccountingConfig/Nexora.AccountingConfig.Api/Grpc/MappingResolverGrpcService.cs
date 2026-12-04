using System.Globalization;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.AccountingConfig.Application.Events;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.Accounts.V1;
using Wolverine;

namespace Nexora.AccountingConfig.Api.Grpc;

/// <summary>
/// gRPC <c>MappingResolver</c> (AccountingEventMapping.md §1.3): resolves an accounting event to lines for the Engine's
/// posting pipeline. Service callers need <c>accounts.event.resolve</c> in their token (P2B-Q17); users only their own organisation.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class MappingResolverGrpcService(IMessageBus bus) : MappingResolver.MappingResolverBase
{
    public override async Task<ResolveReply> Resolve(ResolveRequest request, ServerCallContext context)
    {
        var query = new ResolveMapping(ParseId(request.OrganizationId, "organization_id"), request.EventCode, request.EventVersion, Amounts(request),
            new EventDimensions(string.IsNullOrEmpty(request.BranchId) ? null : ParseId(request.BranchId, "branch_id"), Empty(request.PartyCategory), Empty(request.PaymentMethod)));
        var result = await InternalGrpcCall.RunAsync(context, "accounts.event.resolve", () => bus.InvokeAsync<ResolutionResult>(query, context.CancellationToken));
        var reply = new ResolveReply { EventKnown = result.EventKnown, EventVersion = result.Version, Problem = result.Problem ?? string.Empty, Message = result.Message ?? string.Empty };
        reply.Lines.AddRange(result.Lines.Select(l => new Contracts.Protos.Accounts.V1.ResolvedLine
        {
            Component = l.Component, Side = l.Side, Amount = l.Amount.ToString(CultureInfo.InvariantCulture), AccountSource = l.AccountSource,
            LedgerAccountId = l.LedgerAccountId?.ToString() ?? string.Empty, AccountRole = l.AccountRole ?? string.Empty, RuleId = l.RuleId.ToString(),
            AccountCode = l.AccountCode ?? string.Empty, AccountActive = l.AccountActive, AccountPostingAllowed = l.AccountPostingAllowed, ControlKind = l.ControlKind ?? string.Empty,
        }));
        reply.Unresolved.AddRange(result.Unresolved.Select(u => new Contracts.Protos.Accounts.V1.UnresolvedSide { Component = u.Component, Side = u.Side }));
        return reply;
    }

    private static Dictionary<string, decimal> Amounts(ResolveRequest request)
    {
        var amounts = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var component in request.Components)
        {
            amounts[component.Code] = decimal.TryParse(component.Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
                ? amount
                : throw new RpcException(new Status(StatusCode.InvalidArgument, $"Component {component.Code}: amount must be a decimal number."));
        }

        return amounts;
    }

    private static string? Empty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a GUID."));
}
