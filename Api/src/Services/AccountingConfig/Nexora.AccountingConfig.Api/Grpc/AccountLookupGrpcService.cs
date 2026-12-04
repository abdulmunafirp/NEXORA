using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.AccountingConfig.Application.Chart;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.Accounts.V1;
using Wolverine;

namespace Nexora.AccountingConfig.Api.Grpc;

/// <summary>
/// gRPC <c>AccountLookup</c> for the Accounting Engine (ChartOfAccounts.md §1.6, D4: no local chart replica in the Engine).
/// Requires an authenticated caller (the forwarded user token); answers only for the token's organisation.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class AccountLookupGrpcService(IMessageBus bus) : AccountLookup.AccountLookupBase
{
    public override async Task<GetAccountsReply> GetAccounts(GetAccountsRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var ids = request.AccountIds.Select(id => ParseId(id, "account_ids")).ToList();
        var facts = await InternalGrpcCall.RunAsync(context, "accounts.coa.view", () => bus.InvokeAsync<IReadOnlyList<AccountFactsDto>>(new LookupAccounts(organizationId, ids), context.CancellationToken));
        var reply = new GetAccountsReply();
        reply.Accounts.AddRange(facts.Select(f => new AccountFacts
        {
            Id = f.Id.ToString(),
            Found = f.Found,
            Code = f.Code,
            Name = f.Name,
            Active = f.Active,
            IsPostingAllowed = f.IsPostingAllowed,
            AccountTypeCode = f.AccountTypeCode,
            NormalBalance = f.NormalBalance,
            ControlKind = f.ControlKind ?? string.Empty,
            CurrencyCode = f.CurrencyCode,
            IsOpeningDifference = f.IsOpeningDifference,
            IsRetainedEarnings = f.IsRetainedEarnings,
        }));
        return reply;
    }

    /// <summary>The flagged accounts from the chart snapshot (no extra query).</summary>
    public override async Task<GetFlaggedAccountsReply> GetFlaggedAccounts(GetFlaggedAccountsRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var chart = await InternalGrpcCall.RunAsync(context, "accounts.coa.view", () => bus.InvokeAsync<ChartSnapshotDto>(new LookupChart(organizationId), context.CancellationToken));
        return new GetFlaggedAccountsReply
        {
            OpeningDifferenceAccountId = chart.Accounts.FirstOrDefault(a => a.IsOpeningDifference)?.Id.ToString() ?? string.Empty,
            RetainedEarningsAccountId = chart.Accounts.FirstOrDefault(a => a.IsRetainedEarnings)?.Id.ToString() ?? string.Empty,
        };
    }

    public override async Task<GetChartReply> GetChart(GetChartRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var chart = await InternalGrpcCall.RunAsync(context, "accounts.coa.view", () => bus.InvokeAsync<ChartSnapshotDto>(new LookupChart(organizationId), context.CancellationToken));
        var reply = new GetChartReply();
        reply.Groups.AddRange(chart.Groups.Select(g => new ChartGroup
        {
            Id = g.Id.ToString(),
            ParentId = g.ParentId?.ToString() ?? string.Empty,
            Code = g.Code,
            Name = g.Name,
            AccountTypeCode = g.AccountTypeCode,
            Path = g.Path,
            Depth = g.Depth,
            Active = g.Active,
        }));
        reply.Accounts.AddRange(chart.Accounts.Select(a => new ChartAccount
        {
            Id = a.Id.ToString(),
            GroupId = a.GroupId.ToString(),
            Code = a.Code,
            Name = a.Name,
            AccountTypeCode = a.AccountTypeCode,
            NormalBalance = a.NormalBalance,
            StatementClassificationCode = a.StatementClassificationCode,
            Active = a.Active,
            IsPostingAllowed = a.IsPostingAllowed,
            ControlKind = a.ControlKind ?? string.Empty,
            IsOpeningDifference = a.IsOpeningDifference,
            IsRetainedEarnings = a.IsRetainedEarnings,
            CashFlowCategory = a.CashFlowCategory,
            IsContra = a.IsContra,
        }));
        reply.Classifications.AddRange(chart.Classifications.Select(c => new StatementClassificationInfo
        {
            Code = c.Code,
            Name = c.Name,
            AccountTypeCode = c.AccountTypeCode,
            SortOrder = c.SortOrder,
        }));
        return reply;
    }

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must contain GUIDs."));
}
