using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Sales.Application;
using Nexora.Sales.Application.OldGold;
using Wolverine;

namespace Nexora.Sales.Api.Controllers;

/// <summary>Body of <c>PUT /old-gold/{id}</c>.</summary>
public sealed record UpdateOldGoldReceiptRequest(OldGoldReceiptInput Receipt, uint RowVersion);

/// <summary>Body of the receipt state changes (post, cancel, retry stock).</summary>
public sealed record OldGoldVersionRequest(uint RowVersion);

/// <summary>Old-gold receipts and customer metal balances of the active company (OldGoldExchange.md §5); branch scope applies.</summary>
[Route("api/v1/sales/old-gold")]
public sealed class OldGoldController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(SalesPermissions.OldGoldView)]
    public async Task<ActionResult<ApiResponse<PagedResult<OldGoldReceiptSummaryDto>>>> List([FromQuery] ListOldGoldReceipts query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<OldGoldReceiptSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(SalesPermissions.OldGoldExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<OldGoldReceiptSummaryDto>>>> Export([FromQuery] ExportOldGoldReceipts query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<OldGoldReceiptSummaryDto>>(query, cancellationToken));

    /// <summary>The drawer's options for a branch: locations, accounts, categories, purities, default deduction, the customer's open Custom orders.</summary>
    [HttpGet("form")]
    [HasPermission(SalesPermissions.OldGoldCreate)]
    public async Task<ActionResult<ApiResponse<OldGoldFormDto>>> Form([FromQuery] GetOldGoldForm query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldFormDto>(query, cancellationToken));

    [HttpGet("balances")]
    [HasPermission(SalesPermissions.OldGoldView)]
    public async Task<ActionResult<ApiResponse<PagedResult<CustomerMetalBalanceDto>>>> Balances([FromQuery] ListCustomerMetalBalances query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<CustomerMetalBalanceDto>>(query, cancellationToken));

    [HttpGet("balances/export")]
    [HasPermission(SalesPermissions.OldGoldExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<CustomerMetalBalanceDto>>>> ExportBalances([FromQuery] ExportCustomerMetalBalances query,
        CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<CustomerMetalBalanceDto>>(query, cancellationToken));

    [HttpGet("balances/{id:guid}/ledger")]
    [HasPermission(SalesPermissions.OldGoldView)]
    public async Task<ActionResult<ApiResponse<CustomerMetalLedgerPageDto>>> Ledger(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerMetalLedgerPageDto>(new GetCustomerMetalLedger(id), cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(SalesPermissions.OldGoldView)]
    public async Task<ActionResult<ApiResponse<OldGoldReceiptDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReceiptDto>(new GetOldGoldReceipt(id), cancellationToken));

    /// <summary>The data of the purchase voucher PDF (posted receipts only).</summary>
    [HttpGet("{id:guid}/print")]
    [HasPermission(SalesPermissions.OldGoldPrint)]
    public async Task<ActionResult<ApiResponse<OldGoldReceiptPrintDto>>> Print(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReceiptPrintDto>(new GetOldGoldReceiptPrint(id), cancellationToken));

    /// <summary>The weights, fine rate and values as the save computes them; stores nothing.</summary>
    [HttpPost("preview")]
    [HasPermission(SalesPermissions.OldGoldCreate)]
    public async Task<ActionResult<ApiResponse<OldGoldPreviewDto>>> Preview(PreviewOldGoldReceipt request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldPreviewDto>(request, cancellationToken));

    [HttpPost]
    [HasPermission(SalesPermissions.OldGoldCreate)]
    public async Task<ActionResult<ApiResponse<OldGoldReceiptDto>>> Create(OldGoldReceiptInput receipt, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<OldGoldReceiptDto>(new CreateOldGoldReceipt(receipt), cancellationToken);
        return CreatedResponse($"/api/v1/sales/old-gold/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(SalesPermissions.OldGoldCreate)]
    public async Task<ActionResult<ApiResponse<OldGoldReceiptDto>>> Update(Guid id, UpdateOldGoldReceiptRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReceiptDto>(new UpdateOldGoldReceipt(id, request.Receipt, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(SalesPermissions.OldGoldCreate)]
    public async Task<ActionResult<ApiResponse<OldGoldReceiptDto>>> Cancel(Guid id, OldGoldVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReceiptDto>(new CancelOldGoldReceipt(id, request.RowVersion), cancellationToken));

    /// <summary>KYC, cash payout and today's fine rate checked; submitted to Workflow <c>sales.old-gold</c>; the approval numbers (<c>OG/…</c>) and posts it.</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(SalesPermissions.OldGoldPost)]
    public async Task<ActionResult<ApiResponse<OldGoldReceiptDto>>> Post(Guid id, OldGoldVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReceiptDto>(new PostOldGoldReceipt(id, request.RowVersion), cancellationToken));

    /// <summary>Asks Inventory again to receive the gold after a refusal.</summary>
    [HttpPost("{id:guid}/retry-stock")]
    [HasPermission(SalesPermissions.OldGoldCreate)]
    public async Task<ActionResult<ApiResponse<OldGoldReceiptDto>>> RetryStock(Guid id, OldGoldVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReceiptDto>(new RetryOldGoldStock(id, request.RowVersion), cancellationToken));
}
