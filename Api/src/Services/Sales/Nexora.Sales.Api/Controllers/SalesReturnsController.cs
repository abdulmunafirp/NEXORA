using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Sales.Application;
using Nexora.Sales.Application.Returns;
using Wolverine;

namespace Nexora.Sales.Api.Controllers;

/// <summary>Body of <c>PUT /returns/{id}</c>.</summary>
public sealed record UpdateSalesReturnRequest(SalesReturnInput Return, uint RowVersion);

/// <summary>Body of the return state changes (post, cancel, retry stock).</summary>
public sealed record SalesReturnVersionRequest(uint RowVersion);

/// <summary>Sales returns / GST credit notes of the active company (SalesReturnsAndReceipts.md §5); branch scope applies.</summary>
[Route("api/v1/sales/returns")]
public sealed class SalesReturnsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(SalesPermissions.ReturnView)]
    public async Task<ActionResult<ApiResponse<PagedResult<SalesReturnSummaryDto>>>> List([FromQuery] ListSalesReturns query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<SalesReturnSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(SalesPermissions.ReturnExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<SalesReturnSummaryDto>>>> Export([FromQuery] ExportSalesReturns query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<SalesReturnSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(SalesPermissions.ReturnView)]
    public async Task<ActionResult<ApiResponse<SalesReturnDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesReturnDto>(new GetSalesReturn(id), cancellationToken));

    /// <summary>The data of the GST credit note PDF (posted returns only).</summary>
    [HttpGet("{id:guid}/print")]
    [HasPermission(SalesPermissions.ReturnPrint)]
    public async Task<ActionResult<ApiResponse<SalesReturnPrintDto>>> Print(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesReturnPrintDto>(new GetSalesReturnPrint(id), cancellationToken));

    /// <summary>The credit note figures of the chosen lines and the refund limits, as the save computes them; stores nothing.</summary>
    [HttpPost("preview")]
    [HasPermission(SalesPermissions.ReturnCreate)]
    public async Task<ActionResult<ApiResponse<SalesReturnPreviewDto>>> Preview(PreviewSalesReturn request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesReturnPreviewDto>(request, cancellationToken));

    [HttpPost]
    [HasPermission(SalesPermissions.ReturnCreate)]
    public async Task<ActionResult<ApiResponse<SalesReturnDto>>> Create(SalesReturnInput salesReturn, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<SalesReturnDto>(new CreateSalesReturn(salesReturn), cancellationToken);
        return CreatedResponse($"/api/v1/sales/returns/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(SalesPermissions.ReturnCreate)]
    public async Task<ActionResult<ApiResponse<SalesReturnDto>>> Update(Guid id, UpdateSalesReturnRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesReturnDto>(new UpdateSalesReturn(id, request.Return, request.RowVersion), cancellationToken));

    /// <summary>Cancels a draft; its lines are free for another return.</summary>
    [HttpPost("{id:guid}/cancel")]
    [HasPermission(SalesPermissions.ReturnCreate)]
    public async Task<ActionResult<ApiResponse<SalesReturnDto>>> Cancel(Guid id, SalesReturnVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesReturnDto>(new CancelSalesReturn(id, request.RowVersion), cancellationToken));

    /// <summary>Re-checks and submits the return to Workflow <c>sales.return</c>; the approval numbers (<c>CN/…</c>) and posts it.</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(SalesPermissions.ReturnPost)]
    public async Task<ActionResult<ApiResponse<SalesReturnDto>>> Post(Guid id, SalesReturnVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesReturnDto>(new PostSalesReturn(id, request.RowVersion), cancellationToken));

    /// <summary>Asks Inventory again to take the pieces back after a refusal.</summary>
    [HttpPost("{id:guid}/retry-stock")]
    [HasPermission(SalesPermissions.ReturnPost)]
    public async Task<ActionResult<ApiResponse<SalesReturnDto>>> RetryStock(Guid id, SalesReturnVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesReturnDto>(new RetrySalesReturnStock(id, request.RowVersion), cancellationToken));
}

/// <summary><c>GET invoices/{id}/returnable</c>: the invoice's lines a return can take back (SalesReturnsAndReceipts.md §6).</summary>
[Route("api/v1/sales/invoices")]
public sealed class SalesInvoiceReturnsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("{id:guid}/returnable")]
    [HasPermission(SalesPermissions.ReturnView)]
    public async Task<ActionResult<ApiResponse<ReturnableInvoiceDto>>> Returnable(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReturnableInvoiceDto>(new GetReturnableInvoice(id), cancellationToken));
}
