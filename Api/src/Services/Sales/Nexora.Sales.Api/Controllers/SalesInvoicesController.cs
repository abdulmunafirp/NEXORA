using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Sales.Application;
using Nexora.Sales.Application.Invoices;
using Wolverine;

namespace Nexora.Sales.Api.Controllers;

/// <summary>Body of <c>PUT /invoices/{id}</c>.</summary>
public sealed record UpdateSalesInvoiceRequest(SalesInvoiceInput Invoice, uint RowVersion);

/// <summary>Body of the invoice state changes (post, cancel, retry stock).</summary>
public sealed record SalesInvoiceVersionRequest(uint RowVersion);

/// <summary>Sales tax invoices of the active company (SalesInvoices.md); branch scope applies.</summary>
[Route("api/v1/sales/invoices")]
public sealed class SalesInvoicesController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(SalesPermissions.InvoiceView)]
    public async Task<ActionResult<ApiResponse<PagedResult<SalesInvoiceSummaryDto>>>> List([FromQuery] ListSalesInvoices query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<SalesInvoiceSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(SalesPermissions.InvoiceExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<SalesInvoiceSummaryDto>>>> Export([FromQuery] ExportSalesInvoices query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<SalesInvoiceSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(SalesPermissions.InvoiceView)]
    public async Task<ActionResult<ApiResponse<SalesInvoiceDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesInvoiceDto>(new GetSalesInvoice(id), cancellationToken));

    /// <summary>The data of the GST tax invoice PDF (posted invoices only).</summary>
    [HttpGet("{id:guid}/print")]
    [HasPermission(SalesPermissions.InvoicePrint)]
    public async Task<ActionResult<ApiResponse<SalesInvoicePrintDto>>> Print(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesInvoicePrintDto>(new GetSalesInvoicePrint(id), cancellationToken));

    /// <summary>The live summary of the drawer: the same pricing as the save and the posting; stores and reserves nothing.</summary>
    [HttpPost("preview")]
    [HasPermission(SalesPermissions.InvoiceCreate)]
    public async Task<ActionResult<ApiResponse<SalesInvoicePreviewDto>>> Preview(PreviewSalesInvoice request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesInvoicePreviewDto>(request, cancellationToken));

    /// <summary>Saves a draft and holds its pieces for the draft hold period.</summary>
    [HttpPost]
    [HasPermission(SalesPermissions.InvoiceCreate)]
    public async Task<ActionResult<ApiResponse<SalesInvoiceDto>>> Create(SalesInvoiceInput invoice, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<SalesInvoiceDto>(new CreateSalesInvoice(invoice), cancellationToken);
        return CreatedResponse($"/api/v1/sales/invoices/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(SalesPermissions.InvoiceCreate)]
    public async Task<ActionResult<ApiResponse<SalesInvoiceDto>>> Update(Guid id, UpdateSalesInvoiceRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesInvoiceDto>(new UpdateSalesInvoice(id, request.Invoice, request.RowVersion), cancellationToken));

    /// <summary>Cancels a draft and releases its pieces.</summary>
    [HttpPost("{id:guid}/cancel")]
    [HasPermission(SalesPermissions.InvoiceCreate)]
    public async Task<ActionResult<ApiResponse<SalesInvoiceDto>>> Cancel(Guid id, SalesInvoiceVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesInvoiceDto>(new CancelSalesInvoice(id, request.RowVersion), cancellationToken));

    /// <summary>Re-prices, numbers (<c>SI/…</c>) and posts the invoice, or sends it for approval when an override or discount needs one.</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(SalesPermissions.InvoicePost)]
    public async Task<ActionResult<ApiResponse<SalesInvoiceDto>>> Post(Guid id, SalesInvoiceVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesInvoiceDto>(new PostSalesInvoice(id, request.RowVersion), cancellationToken));

    /// <summary>Asks Inventory again to issue the stock after a refusal.</summary>
    [HttpPost("{id:guid}/retry-stock")]
    [HasPermission(SalesPermissions.InvoicePost)]
    public async Task<ActionResult<ApiResponse<SalesInvoiceDto>>> RetryStock(Guid id, SalesInvoiceVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SalesInvoiceDto>(new RetrySalesInvoiceStock(id, request.RowVersion), cancellationToken));
}
