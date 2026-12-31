using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Sales.Application;
using Nexora.Sales.Application.Invoices;
using Nexora.Sales.Application.Orders;
using Nexora.Sales.Application.Pricing;
using Wolverine;

namespace Nexora.Sales.Api.Controllers;

/// <summary>Body of <c>PUT /orders/{id}</c>.</summary>
public sealed record UpdateSalesOrderRequest(SalesOrderInput Order, uint RowVersion);

/// <summary>Body of the order state changes (ready, retry job order).</summary>
public sealed record SalesOrderVersionRequest(uint RowVersion);

/// <summary>Body of <c>POST /orders/{id}/confirm</c>; <c>Advance</c> = <i>Receive a booking advance now</i> (C8b).</summary>
public sealed record ConfirmSalesOrderRequest(uint RowVersion, SalesAdvanceInput? Advance = null);

/// <summary>Body of <c>POST /orders/{id}/advance</c> (C8b).</summary>
public sealed record ReceiveSalesOrderAdvanceRequest(decimal? Amount, string? Mode, Guid? BankAccountId, string? Reference, uint RowVersion);

/// <summary>Body of <c>POST /orders/{id}/cancel</c>: a draft or a confirmed order; an order holding advances splits them into refund and forfeit.</summary>
public sealed record CancelSalesOrderRequest(
    string? Reason, uint RowVersion, decimal? RefundAmount = null, decimal? ForfeitAmount = null, string? RefundMode = null, Guid? RefundBankAccountId = null);

/// <summary>Body of <c>PUT /orders/{id}/schedule</c>: promised delivery and notes, the only terms that change after confirmation.</summary>
public sealed record RescheduleSalesOrderRequest(DateOnly? PromisedDate, string? Note, uint RowVersion);

/// <summary>Sales orders of the active company (SalesOrders.md §2, §5); branch scope applies.</summary>
[Route("api/v1/sales/orders")]
public sealed class SalesOrdersController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(SalesPermissions.OrderView)]
    public async Task<ActionResult<ApiResponse<PagedResult<SalesOrderSummaryDto>>>> List([FromQuery] ListSalesOrders query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<SalesOrderSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(SalesPermissions.OrderExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<SalesOrderSummaryDto>>>> Export([FromQuery] ExportSalesOrders query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<SalesOrderSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(SalesPermissions.OrderView)]
    public async Task<ActionResult<ApiResponse<SalesOrderDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesOrderDto>(new GetSalesOrder(id), cancellationToken));

    /// <summary>C9b: the data of the order PDF (confirmed orders).</summary>
    [HttpGet("{id:guid}/print")]
    [HasPermission(SalesPermissions.OrderPrint)]
    public async Task<ActionResult<ApiResponse<SalesOrderPrintDto>>> Print(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesOrderPrintDto>(new GetSalesOrderPrint(id), cancellationToken));

    /// <summary>C9b: the data of an advance receipt PDF of the order.</summary>
    [HttpGet("{id:guid}/advances/{advanceId:guid}/print")]
    [HasPermission(SalesPermissions.OrderPrint)]
    public async Task<ActionResult<ApiResponse<SalesAdvancePrintDto>>> AdvancePrint(Guid id, Guid advanceId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesAdvancePrintDto>(new GetSalesAdvancePrint(id, advanceId), cancellationToken));

    [HttpPost]
    [HasPermission(SalesPermissions.OrderCreate)]
    public async Task<ActionResult<ApiResponse<SalesOrderDto>>> Create(SalesOrderInput order, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<SalesOrderDto>(new CreateSalesOrder(order), cancellationToken);
        return CreatedResponse($"/api/v1/sales/orders/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(SalesPermissions.OrderCreate)]
    public async Task<ActionResult<ApiResponse<SalesOrderDto>>> Update(Guid id, UpdateSalesOrderRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesOrderDto>(new UpdateSalesOrder(id, request.Order, request.RowVersion), cancellationToken));

    /// <summary>
    /// Cancels a draft (<c>sales.order.create</c>) or a confirmed order (<c>sales.order.cancel</c>; with advance through Workflow). The key
    /// depends on the order's status, so the service checks it (one key per attribute).
    /// </summary>
    [HttpPost("{id:guid}/cancel")]
    [HasPermission(SalesPermissions.OrderView)]
    public async Task<ActionResult<ApiResponse<SalesOrderDto>>> Cancel(Guid id, CancelSalesOrderRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesOrderDto>(new CancelSalesOrder(
            id, request.Reason, request.RowVersion, request.RefundAmount, request.ForfeitAmount, request.RefundMode, request.RefundBankAccountId), cancellationToken));

    /// <summary>Locks the rates of a rate-fixed order, reserves the pieces of a stock reservation, numbers it (<c>SO/…</c>) and freezes its terms.</summary>
    [HttpPost("{id:guid}/confirm")]
    [HasPermission(SalesPermissions.OrderConfirm)]
    public async Task<ActionResult<ApiResponse<SalesOrderDto>>> Confirm(Guid id, ConfirmSalesOrderRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesOrderDto>(new ConfirmSalesOrder(id, request.RowVersion, request.Advance), cancellationToken));

    /// <summary>Receives a booking advance (<c>AR/…</c>) on a confirmed, in-production or ready order (C8b).</summary>
    [HttpPost("{id:guid}/advance")]
    [HasPermission(SalesPermissions.OrderAdvance)]
    public async Task<ActionResult<ApiResponse<SalesOrderDto>>> Advance(Guid id, ReceiveSalesOrderAdvanceRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesOrderDto>(new ReceiveSalesOrderAdvance(
            id, new SalesAdvanceInput(request.Amount, request.Mode, request.BankAccountId, request.Reference), request.RowVersion), cancellationToken));

    /// <summary>Asks Purchasing again for the job order after a refusal (C8b).</summary>
    [HttpPost("{id:guid}/retry-job-order")]
    [HasPermission(SalesPermissions.OrderConfirm)]
    public async Task<ActionResult<ApiResponse<SalesOrderDto>>> RetryJobOrder(Guid id, SalesOrderVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesOrderDto>(new RetrySalesJobOrder(id, request.RowVersion), cancellationToken));

    [HttpPut("{id:guid}/schedule")]
    [HasPermission(SalesPermissions.OrderEdit)]
    public async Task<ActionResult<ApiResponse<SalesOrderDto>>> Schedule(Guid id, RescheduleSalesOrderRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesOrderDto>(new RescheduleSalesOrder(id, request.PromisedDate, request.Note, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/ready")]
    [HasPermission(SalesPermissions.OrderEdit)]
    public async Task<ActionResult<ApiResponse<SalesOrderDto>>> Ready(Guid id, SalesOrderVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesOrderDto>(new MarkSalesOrderReady(id, request.RowVersion), cancellationToken));
}

/// <summary>The price engine (SalesOrders.md §1): the estimate of lines at today's (or the order's locked) rates and output GST.</summary>
[Route("api/v1/sales/price")]
public sealed class SalesPriceController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Needs <c>sales.order.create</c> or <c>sales.order.edit</c> (checked by the service: one key per attribute).</summary>
    [HttpPost("preview")]
    public async Task<ActionResult<ApiResponse<PricePreviewDto>>> Preview(PreviewPrice request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PricePreviewDto>(request, cancellationToken));
}

/// <summary>
/// Options of the <i>New order</i> and (C9) <i>New sale invoice</i> drawers. Options, customers, bank accounts and rates serve both screens:
/// <c>sales.order.view</c> or <c>sales.invoice.view</c>, checked by the service (one key per attribute).
/// </summary>
[Route("api/v1/sales/form")]
public sealed class SalesFormController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Branches in scope, sale categories with their pricing defaults, karats, today, the order settings and the invoice limits.</summary>
    [HttpGet("options")]
    public async Task<ActionResult<ApiResponse<SalesFormOptionsDto>>> Options(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesFormOptionsDto>(new GetSalesFormOptions(), cancellationToken));

    [HttpGet("customers")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SalesPartyOptionDto>>>> Customers([FromQuery] SearchSalesCustomers query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<SalesPartyOptionDto>>(query, cancellationToken));

    /// <summary>The branch's walk-in customer (C9 invoices).</summary>
    [HttpGet("walk-in")]
    [HasPermission(SalesPermissions.InvoiceView)]
    public async Task<ActionResult<ApiResponse<SalesWalkInDto>>> WalkIn([FromQuery] GetSalesWalkIn query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesWalkInDto>(query, cancellationToken));

    /// <summary>C9b: the customer's open AR advances for an <c>Advance</c> tender (Engine unanswered → 503).</summary>
    [HttpGet("open-advances")]
    [HasPermission(SalesPermissions.InvoiceView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SalesOpenAdvanceDto>>>> OpenAdvances([FromQuery] GetSalesOpenAdvances query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<SalesOpenAdvanceDto>>(query, cancellationToken));

    /// <summary>A piece for an invoice line: its HUID, the category's HUID rule and whether it can be sold (C9).</summary>
    [HttpGet("invoice-piece")]
    [HasPermission(SalesPermissions.InvoiceView)]
    public async Task<ActionResult<ApiResponse<SalesInvoicePieceDto>>> InvoicePiece([FromQuery] GetSalesInvoicePiece query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesInvoicePieceDto>(query, cancellationToken));

    /// <summary>C14b: the named customer's open old-gold balances at the branch for the invoice drawer's <i>Old gold</i> block (OldGoldExchange.md §5).</summary>
    [HttpGet("old-gold-balance")]
    [HasPermission(SalesPermissions.InvoiceView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SalesOldGoldBalanceDto>>>> OldGoldBalance([FromQuery] GetSalesOldGoldBalance query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<SalesOldGoldBalanceDto>>(query, cancellationToken));

    [HttpGet("karigars")]
    [HasPermission(SalesPermissions.OrderView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SalesPartyOptionDto>>>> Karigars([FromQuery] SearchSalesKarigars query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<SalesPartyOptionDto>>(query, cancellationToken));

    [HttpGet("bank-accounts")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SalesBankAccountDto>>>> BankAccounts([FromQuery] GetSalesBankAccounts query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<SalesBankAccountDto>>(query, cancellationToken));

    [HttpGet("pieces")]
    [HasPermission(SalesPermissions.OrderView)]
    public async Task<ActionResult<ApiResponse<SalesPieceDto>>> Pieces([FromQuery] GetSalesPiece query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesPieceDto>(query, cancellationToken));

    [HttpGet("rates")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SalesRateDto>>>> Rates([FromQuery] GetSalesRates query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<SalesRateDto>>(query, cancellationToken));
}
