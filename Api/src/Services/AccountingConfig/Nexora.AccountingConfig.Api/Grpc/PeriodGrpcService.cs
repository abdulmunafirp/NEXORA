using System.Globalization;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.AccountingConfig.Application.Calendar;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.Accounts.V1;
using Wolverine;

namespace Nexora.AccountingConfig.Api.Grpc;

/// <summary>
/// gRPC <c>PeriodService</c> for the Accounting Engine (FinancialPeriods.md §1.4, D3/D4). Requires an authenticated caller
/// (the forwarded user token); answers only for the token's organisation. Never cached on this side.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class PeriodGrpcService(IMessageBus bus) : PeriodService.PeriodServiceBase
{
    private const string DateFormat = "yyyy-MM-dd";

    public override async Task<PeriodReply> GetPeriodForDate(GetPeriodForDateRequest request, ServerCallContext context)
    {
        var query = new LookupPeriodForDate(ParseId(request.OrganizationId, "organization_id"), ParseDate(request.Date, "date"));
        var result = await InternalGrpcCall.RunAsync(context, "accounts.year.view", () => bus.InvokeAsync<PeriodLookupResult>(query, context.CancellationToken));
        return result.Period is null ? new PeriodReply { Found = false } : ToReply(result.Period);
    }

    public override async Task<PeriodReply> GetPeriod(GetPeriodRequest request, ServerCallContext context)
    {
        var query = new LookupPeriod(ParseId(request.OrganizationId, "organization_id"), ParseId(request.PeriodId, "period_id"));
        var result = await InternalGrpcCall.RunAsync(context, "accounts.year.view", () => bus.InvokeAsync<PeriodLookupResult>(query, context.CancellationToken));
        return result.Period is null ? throw new RpcException(new Status(StatusCode.NotFound, "Financial period not found.")) : ToReply(result.Period);
    }

    public override async Task<ListPeriodsReply> ListPeriods(ListPeriodsRequest request, ServerCallContext context)
    {
        var query = new LookupPeriods(ParseId(request.OrganizationId, "organization_id"), ParseDate(request.From, "from"), ParseDate(request.To, "to"));
        var periods = await InternalGrpcCall.RunAsync(context, "accounts.year.view", () => bus.InvokeAsync<IReadOnlyList<FinancialPeriodDto>>(query, context.CancellationToken));
        var reply = new ListPeriodsReply();
        reply.Periods.AddRange(periods.Select(ToReply));
        return reply;
    }

    private static PeriodReply ToReply(FinancialPeriodDto p) => new()
    {
        Found = true,
        PeriodId = p.Id.ToString(),
        YearId = p.YearId.ToString(),
        YearCode = p.YearCode,
        Number = p.Number,
        Name = p.Name,
        StartDate = p.StartDate.ToString(DateFormat, CultureInfo.InvariantCulture),
        EndDate = p.EndDate.ToString(DateFormat, CultureInfo.InvariantCulture),
        Status = p.Status,
        YearStartDate = p.YearStartDate?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? string.Empty,
        YearEndDate = p.YearEndDate?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a GUID."));

    private static DateOnly ParseDate(string value, string field) =>
        DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a date yyyy-MM-dd."));
}
