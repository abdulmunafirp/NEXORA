using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.Protos.Accounts.V1;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Grpc;

/// <summary>
/// gRPC <c>PostingStatus</c> for Accounting Configuration (FinancialPeriods.md §1.3, ChartOfAccounts.md §1.4). Requires
/// an authenticated caller (the forwarded user token); answers only for the token's organisation, for every branch.
/// </summary>
[Authorize]
public sealed class PostingStatusGrpcService(IMessageBus bus) : PostingStatus.PostingStatusBase
{
    public override async Task<PendingForPeriodReply> GetPendingForPeriod(GetPendingForPeriodRequest request, ServerCallContext context)
    {
        var query = new GetPendingForPeriod(ParseId(request.OrganizationId, "organization_id"), ParseId(request.PeriodId, "period_id"));
        var pending = await Run(() => bus.InvokeAsync<PendingForPeriodDto>(query, context.CancellationToken));
        return new PendingForPeriodReply { Submitted = pending.Submitted, UnderApproval = pending.UnderApproval, Approved = pending.Approved, OpenExceptions = pending.OpenExceptions };
    }

    public override async Task<AccountActivityReply> GetAccountActivity(GetAccountActivityRequest request, ServerCallContext context)
    {
        var query = new GetAccountActivity(ParseId(request.OrganizationId, "organization_id"), ParseId(request.AccountId, "account_id"));
        var activity = await Run(() => bus.InvokeAsync<AccountActivityDto>(query, context.CancellationToken));
        return new AccountActivityReply { HasPostings = activity.HasPostings, BalanceIsZero = activity.BalanceIsZero, PendingJournalCount = activity.PendingJournalCount };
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
