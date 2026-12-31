using Microsoft.AspNetCore.Mvc;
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
/// Phase 4 C12a operational reports of the active company (OperationalReports.md §2.1–§2.4): permission of the family, operational data
/// ready (503 with <c>Retry-After</c> while it loads – the first request starts the load), branch scope (403 for foreign units), one
/// read-only snapshot, 413 above the row cap. Export and print go through <c>POST {report}/export-log</c> with the family keys.
/// </summary>
[Route("api/v1/reports")]
[ReportExceptionFilter]
public sealed class OperationalReportsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Posted sales invoices and returns (returns negative) by document or line; totals over the whole range.</summary>
    [HttpGet("sales-register")]
    [HasPermission(ReportingPermissions.SalesView)]
    public async Task<ActionResult<ApiResponse<SalesRegisterDto>>> SalesRegister(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid[]? unitIds, [FromQuery] string[]? types, [FromQuery] Guid? customerId,
        [FromQuery] Guid[]? mainCategoryIds, [FromQuery] Guid[]? categoryIds, [FromQuery] string? level, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<SalesRegisterDto>(new GetSalesRegister(from, to, unitIds, types, customerId, mainCategoryIds, categoryIds, level, pageNumber, pageSize),
            cancellationToken));

    /// <summary>Posted supplier bills and purchase returns (returns negative) by document or line.</summary>
    [HttpGet("purchase-register")]
    [HasPermission(ReportingPermissions.PurchasesView)]
    public async Task<ActionResult<ApiResponse<PurchaseRegisterDto>>> PurchaseRegister(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid[]? unitIds, [FromQuery] string[]? types, [FromQuery] Guid? partyId,
        [FromQuery] string[]? kinds, [FromQuery] Guid[]? mainCategoryIds, [FromQuery] Guid[]? categoryIds, [FromQuery] string? level, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PurchaseRegisterDto>(new GetPurchaseRegister(from, to, unitIds, types, partyId, kinds, mainCategoryIds, categoryIds, level, pageNumber, pageSize),
            cancellationToken));

    /// <summary>Output and input tax by rate, HSN + rate or place-of-supply state + rate, with B2B / B2C and intra / inter-state split.</summary>
    [HttpGet("gst-summary")]
    [HasPermission(ReportingPermissions.GstView)]
    public async Task<ActionResult<ApiResponse<GstSummaryDto>>> GstSummary(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid[]? unitIds, [FromQuery] string? groupBy, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<GstSummaryDto>(new GetGstSummary(from, to, unitIds, groupBy), cancellationToken));

    /// <summary>Confirmed sales orders (default: the open statuses) with days to promise / overdue at the as-of date.</summary>
    [HttpGet("order-book")]
    [HasPermission(ReportingPermissions.SalesView)]
    public async Task<ActionResult<ApiResponse<OrderBookDto>>> OrderBook(
        [FromQuery] DateOnly? asOf, [FromQuery] Guid[]? unitIds, [FromQuery] string[]? statuses, [FromQuery] Guid? karigarId, [FromQuery] Guid? customerId,
        [FromQuery] Guid[]? mainCategoryIds, [FromQuery] Guid[]? categoryIds, [FromQuery] bool overdueOnly = false, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<OrderBookDto>(new GetOrderBook(asOf, unitIds, statuses, karigarId, customerId, mainCategoryIds, categoryIds, overdueOnly, pageNumber, pageSize),
            cancellationToken));

    /// <summary>C12b: on-hand stock as of a date by branch, location, main category, category and purity (value null without inventory.cost.view).</summary>
    [HttpGet("stock-summary")]
    [HasPermission(ReportingPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<StockSummaryDto>>> StockSummary(
        [FromQuery] DateOnly? asOf, [FromQuery] Guid[]? unitIds, [FromQuery] Guid[]? locationIds, [FromQuery] Guid[]? mainCategoryIds, [FromQuery] Guid[]? categoryIds,
        [FromQuery] Guid[]? purityIds,
        [FromQuery] string[]? groupBy, [FromServices] IPermissionEvaluator permissions, [FromQuery] bool includeZero = false, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<StockSummaryDto>(
            new GetStockSummary(asOf, unitIds, locationIds, mainCategoryIds, categoryIds, purityIds, groupBy, includeZero, await HoldsAsync(permissions, ReportingPermissions.InventoryCostView, cancellationToken)),
            cancellationToken));

    /// <summary>C12b: movements into and out of the selection with opening, running and closing pieces, weights and value.</summary>
    [HttpGet("stock-ledger")]
    [HasPermission(ReportingPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<StockLedgerDto>>> StockLedger(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid[]? unitIds, [FromQuery] Guid[]? locationIds, [FromQuery] Guid[]? mainCategoryIds,
        [FromQuery] Guid[]? categoryIds,
        [FromQuery] Guid[]? purityIds, [FromQuery] string? tag, [FromQuery] string? lot, [FromQuery] string[]? movementTypes, [FromServices] IPermissionEvaluator permissions,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<StockLedgerDto>(
            new GetStockLedger(from, to, unitIds, locationIds, mainCategoryIds, categoryIds, purityIds, tag, lot, movementTypes,
                await HoldsAsync(permissions, ReportingPermissions.InventoryCostView, cancellationToken), pageNumber, pageSize), cancellationToken));

    /// <summary>C12b: karigar metal balances per karigar and metal with the FIFO ageing of the metal with the karigar.</summary>
    [HttpGet("karigar-metal")]
    [HasPermission(ReportingPermissions.PurchasesView)]
    public async Task<ActionResult<ApiResponse<KarigarMetalDto>>> KarigarMetal(
        [FromQuery] DateOnly? asOf, [FromQuery] Guid[]? unitIds, [FromQuery] Guid? partyId, [FromQuery] Guid[]? metalIds, [FromQuery] bool includeZero = false,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<KarigarMetalDto>(new GetKarigarMetal(asOf, unitIds, partyId, metalIds, includeZero), cancellationToken));

    /// <summary>C12b: the karigar's metal entries in the range with opening, running and closing balance per metal.</summary>
    [HttpGet("karigar-metal/{partyId:guid}/entries")]
    [HasPermission(ReportingPermissions.PurchasesView)]
    public async Task<ActionResult<ApiResponse<KarigarEntriesDto>>> KarigarEntries(
        Guid partyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid[]? unitIds, [FromQuery] Guid[]? metalIds, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<KarigarEntriesDto>(new GetKarigarEntries(partyId, from, to, unitIds, metalIds), cancellationToken));

    /// <summary>C12b: end-of-day board rates per purity of a metal, with the rate changes in the range.</summary>
    [HttpGet("board-rate-history")]
    [HasPermission(ReportingPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<BoardRateHistoryDto>>> BoardRateHistory(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? metalId, [FromQuery] Guid[]? purityIds, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<BoardRateHistoryDto>(new GetBoardRateHistory(from, to, metalId, purityIds), cancellationToken));

    /// <summary>Whether the caller holds a permission (value columns, dashboard widgets); an unavailable decision fails the request (503).</summary>
    internal async Task<bool> HoldsAsync(IPermissionEvaluator permissions, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return await permissions.EvaluateAsync(User, key, cancellationToken) switch
        {
            PermissionDecision.Granted => true,
            PermissionDecision.Denied => false,
            _ => throw new AuthorizationUnavailableException(),
        };
    }
}
