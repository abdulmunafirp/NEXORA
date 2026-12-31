using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Reports;
using Wolverine;

namespace Nexora.Reporting.Api.Controllers;

/// <summary>
/// Financial reports of the active company (FinancialReports.md §1.3, §1.6; C3 – APIs only, D5). Every report: permission of its
/// family, company ready (else 503 with <c>Retry-After</c>, D3 / D9), branch scope (403 for foreign units, D7), one read-only
/// snapshot (D1), freshness and reconciliation status in <c>meta</c> (D10).
/// </summary>
[Route("api/v1/reports")]
[ReportExceptionFilter]
public sealed class ReportsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Trial Balance as of a date or for a range of whole periods; <c>level=account|group:{depth}</c>, <c>columns=total|branch</c>.</summary>
    [HttpGet("trial-balance")]
    [HasPermission(ReportingPermissions.StatementsView)]
    public async Task<ActionResult<ApiResponse<ReportTrialBalanceDto>>> TrialBalance(
        [FromQuery] DateOnly? asOf, [FromQuery] Guid? periodFrom, [FromQuery] Guid? periodTo, [FromQuery] string? level, [FromQuery] Guid[]? unitIds,
        [FromQuery] bool includeZero = false, [FromQuery] string? columns = null, [FromQuery] string? comparative = null, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<ReportTrialBalanceDto>(new GetReportTrialBalance(asOf, periodFrom, periodTo, level, unitIds, includeZero, columns, comparative), cancellationToken));

    /// <summary>
    /// Cash Flow (indirect) over whole periods from the effective <c>CF</c> layout; <c>level=line|account</c>, <c>columns=total|branch</c>,
    /// <c>comparative=previousPeriod|previousYear</c> (not with branch columns). The check line is never plugged.
    /// </summary>
    [HttpGet("cash-flow")]
    [HasPermission(ReportingPermissions.StatementsView)]
    public async Task<ActionResult<ApiResponse<CashFlowDto>>> CashFlow(
        [FromQuery] Guid? periodFrom, [FromQuery] Guid? periodTo, [FromQuery] string? level, [FromQuery] Guid[]? unitIds, [FromQuery] bool includeZero = false,
        [FromQuery] string? columns = null, [FromQuery] string? comparative = null, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<CashFlowDto>(new GetCashFlow(periodFrom, periodTo, level, unitIds, includeZero, columns, comparative), cancellationToken));

    /// <summary>Profit and Loss over whole periods from the effective <c>PL</c> layout; <c>level=line|account</c>, <c>columns=total|branch</c>, <c>comparative=previousPeriod|previousYear</c>.</summary>
    [HttpGet("profit-and-loss")]
    [HasPermission(ReportingPermissions.StatementsView)]
    public async Task<ActionResult<ApiResponse<ProfitAndLossDto>>> ProfitAndLoss(
        [FromQuery] Guid? periodFrom, [FromQuery] Guid? periodTo, [FromQuery] string? level, [FromQuery] Guid[]? unitIds, [FromQuery] bool includeZero = false,
        [FromQuery] string? columns = null, [FromQuery] string? comparative = null, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<ProfitAndLossDto>(new GetProfitAndLoss(periodFrom, periodTo, level, unitIds, includeZero, columns, comparative), cancellationToken));

    /// <summary>Balance Sheet as of a date from the effective <c>BS</c> layout; <c>checkPassed</c> when the check line is zero (never plugged).</summary>
    [HttpGet("balance-sheet")]
    [HasPermission(ReportingPermissions.StatementsView)]
    public async Task<ActionResult<ApiResponse<BalanceSheetDto>>> BalanceSheet(
        [FromQuery] DateOnly? asOf, [FromQuery] string? level, [FromQuery] Guid[]? unitIds, [FromQuery] bool includeZero = false, [FromQuery] string? comparative = null,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<BalanceSheetDto>(new GetBalanceSheet(asOf, level, unitIds, includeZero, comparative), cancellationToken));

    /// <summary>General Ledger: period range or dates; accounts optional; offset paging over the ledger order; 413 above the row cap.</summary>
    [HttpGet("general-ledger")]
    [HasPermission(ReportingPermissions.LedgerView)]
    public async Task<ActionResult<ApiResponse<LedgerReportDto>>> GeneralLedger(
        [FromQuery] Guid? periodFrom, [FromQuery] Guid? periodTo, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid[]? accountIds, [FromQuery] Guid[]? unitIds,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<LedgerReportDto>(new GetGeneralLedger(periodFrom, periodTo, from, to, accountIds, unitIds, pageNumber, pageSize), cancellationToken));

    /// <summary>Account Ledger: one account, optional party filter; an unsynchronised account with rows in scope answers with placeholders (X12).</summary>
    [HttpGet("account-ledger")]
    [HasPermission(ReportingPermissions.LedgerView)]
    public async Task<ActionResult<ApiResponse<LedgerReportDto>>> AccountLedger(
        [FromQuery] Guid accountId, [FromQuery] Guid? periodFrom, [FromQuery] Guid? periodTo, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? partyId,
        [FromQuery] Guid[]? unitIds, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<LedgerReportDto>(new GetAccountLedger(accountId, periodFrom, periodTo, from, to, partyId, unitIds, pageNumber, pageSize), cancellationToken));

    /// <summary>
    /// Management dashboard (C11, ManagementDashboard.md §2) for [<paramref name="from"/>, <paramref name="to"/>]. Each widget needs the view
    /// key of the report it summarises (K3) – checked here without a denial audit; a missing key hides the widget.
    /// </summary>
    [HttpGet("dashboard")]
    [HasPermission(ReportingPermissions.DashboardView)]
    public async Task<ActionResult<ApiResponse<DashboardDto>>> Dashboard(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid[]? unitIds, [FromServices] IPermissionEvaluator permissions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        async Task<bool> Holds(string key) => await permissions.EvaluateAsync(User, key, cancellationToken) switch
        {
            PermissionDecision.Granted => true,
            PermissionDecision.Denied => false,
            _ => throw new AuthorizationUnavailableException(),
        };

        var query = new GetDashboard(from, to, unitIds, await Holds(ReportingPermissions.StatementsView), await Holds(ReportingPermissions.RegistersView),
            await Holds(ReportingPermissions.ReceivablesView), await Holds(ReportingPermissions.PayablesView), await Holds(ReportingPermissions.SalesView),
            await Holds(ReportingPermissions.StockView), await Holds(ReportingPermissions.PurchasesView), await Holds(ReportingPermissions.InventoryCostView));
        return OkResponse(await bus.InvokeAsync<DashboardDto>(query, cancellationToken));
    }
}

/// <summary>
/// Reporting-local error mapping (D4): 413 <c>report.too_large</c> with the row count and limit, and 503
/// <c>dependency_unavailable</c> with <c>Retry-After</c> while the company is not ready. Everything else goes to the shared handler.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ReportExceptionFilterAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        switch (context.Exception)
        {
            case ReportTooLargeException tooLarge:
                var body = ApiResponse.Fail(StatusCodes.Status413PayloadTooLarge, tooLarge.Message, [new ApiError(ReportTooLargeException.ErrorCode, tooLarge.Message)]);
                context.Result = new ObjectResult(new { body.Success, body.StatusCode, body.Message, body.Errors, Data = new { rowCount = tooLarge.RowCount, limit = tooLarge.Limit } })
                {
                    StatusCode = StatusCodes.Status413PayloadTooLarge,
                };
                context.ExceptionHandled = true;
                break;
            case ReportNotReadyException notReady:
                context.HttpContext.Response.Headers.RetryAfter = ReportNotReadyException.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                context.Result = new ObjectResult(ApiResponse.Fail(StatusCodes.Status503ServiceUnavailable, notReady.Message,
                    [new ApiError(DependencyUnavailableException.Code, notReady.Message)]))
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable,
                };
                context.ExceptionHandled = true;
                break;
        }
    }
}
