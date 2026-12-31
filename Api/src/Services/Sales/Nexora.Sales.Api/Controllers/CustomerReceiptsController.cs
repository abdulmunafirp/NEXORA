using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Sales.Application;
using Nexora.Sales.Application.Receipts;
using Wolverine;

namespace Nexora.Sales.Api.Controllers;

/// <summary>Body of <c>PUT /receipts/{id}</c>.</summary>
public sealed record UpdateCustomerReceiptRequest(CustomerReceiptInput Receipt, uint RowVersion);

/// <summary>Body of <c>PUT /refunds/{id}</c>.</summary>
public sealed record UpdateCustomerRefundRequest(CustomerRefundInput Refund, uint RowVersion);

/// <summary>Body of the receipt / refund state changes (post, cancel).</summary>
public sealed record CustomerMoneyVersionRequest(uint RowVersion);

/// <summary>Customer receipts of the active company (SalesReturnsAndReceipts.md §2); branch scope applies.</summary>
[Route("api/v1/sales/receipts")]
public sealed class CustomerReceiptsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(SalesPermissions.ReceiptView)]
    public async Task<ActionResult<ApiResponse<PagedResult<CustomerMoneySummaryDto>>>> List([FromQuery] ListCustomerReceipts query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<CustomerMoneySummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(SalesPermissions.ReceiptExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<CustomerMoneySummaryDto>>>> Export([FromQuery] ExportCustomerReceipts query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<CustomerMoneySummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(SalesPermissions.ReceiptView)]
    public async Task<ActionResult<ApiResponse<CustomerReceiptDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerReceiptDto>(new GetCustomerReceipt(id), cancellationToken));

    /// <summary>The data of the receipt PDF (posted receipts only).</summary>
    [HttpGet("{id:guid}/print")]
    [HasPermission(SalesPermissions.ReceiptPrint)]
    public async Task<ActionResult<ApiResponse<CustomerReceiptPrintDto>>> Print(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerReceiptPrintDto>(new GetCustomerReceiptPrint(id), cancellationToken));

    [HttpPost]
    [HasPermission(SalesPermissions.ReceiptCreate)]
    public async Task<ActionResult<ApiResponse<CustomerReceiptDto>>> Create(CustomerReceiptInput receipt, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<CustomerReceiptDto>(new CreateCustomerReceipt(receipt), cancellationToken);
        return CreatedResponse($"/api/v1/sales/receipts/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(SalesPermissions.ReceiptCreate)]
    public async Task<ActionResult<ApiResponse<CustomerReceiptDto>>> Update(Guid id, UpdateCustomerReceiptRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerReceiptDto>(new UpdateCustomerReceipt(id, request.Receipt, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(SalesPermissions.ReceiptCreate)]
    public async Task<ActionResult<ApiResponse<CustomerReceiptDto>>> Cancel(Guid id, CustomerMoneyVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerReceiptDto>(new CancelCustomerReceipt(id, request.RowVersion), cancellationToken));

    /// <summary>Re-checks the receipt and submits it to Workflow <c>sales.receipt</c>; the approval posts it (<c>CR/…</c>).</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(SalesPermissions.ReceiptPost)]
    public async Task<ActionResult<ApiResponse<CustomerReceiptDto>>> Post(Guid id, CustomerMoneyVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerReceiptDto>(new PostCustomerReceipt(id, request.RowVersion), cancellationToken));
}

/// <summary>Customer refunds of the active company (SalesReturnsAndReceipts.md §3); branch scope applies.</summary>
[Route("api/v1/sales/refunds")]
public sealed class CustomerRefundsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(SalesPermissions.ReceiptView)]
    public async Task<ActionResult<ApiResponse<PagedResult<CustomerMoneySummaryDto>>>> List([FromQuery] ListCustomerRefunds query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<CustomerMoneySummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(SalesPermissions.ReceiptView)]
    public async Task<ActionResult<ApiResponse<CustomerRefundDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerRefundDto>(new GetCustomerRefund(id), cancellationToken));

    /// <summary>The data of the refund voucher PDF (posted refunds only).</summary>
    [HttpGet("{id:guid}/print")]
    [HasPermission(SalesPermissions.ReceiptPrint)]
    public async Task<ActionResult<ApiResponse<CustomerRefundPrintDto>>> Print(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerRefundPrintDto>(new GetCustomerRefundPrint(id), cancellationToken));

    [HttpPost]
    [HasPermission(SalesPermissions.ReceiptRefund)]
    public async Task<ActionResult<ApiResponse<CustomerRefundDto>>> Create(CustomerRefundInput refund, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<CustomerRefundDto>(new CreateCustomerRefund(refund), cancellationToken);
        return CreatedResponse($"/api/v1/sales/refunds/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(SalesPermissions.ReceiptRefund)]
    public async Task<ActionResult<ApiResponse<CustomerRefundDto>>> Update(Guid id, UpdateCustomerRefundRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerRefundDto>(new UpdateCustomerRefund(id, request.Refund, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(SalesPermissions.ReceiptRefund)]
    public async Task<ActionResult<ApiResponse<CustomerRefundDto>>> Cancel(Guid id, CustomerMoneyVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerRefundDto>(new CancelCustomerRefund(id, request.RowVersion), cancellationToken));

    /// <summary>Re-checks the refund and submits it to Workflow <c>sales.refund</c>; the approval posts it (<c>RF/…</c>).</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(SalesPermissions.ReceiptRefund)]
    public async Task<ActionResult<ApiResponse<CustomerRefundDto>>> Post(Guid id, CustomerMoneyVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerRefundDto>(new PostCustomerRefund(id, request.RowVersion), cancellationToken));
}

/// <summary>C10a lookups of the receipt, refund and invoice drawers (Engine unanswered → 503).</summary>
[Route("api/v1/sales/form")]
public sealed class CustomerMoneyFormController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>The receipt grid: the customer's open invoices (and opening balances) in the user's branches, oldest due first.</summary>
    [HttpGet("open-debits")]
    [HasPermission(SalesPermissions.ReceiptView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CustomerOpenItemDto>>>> OpenDebits([FromQuery] GetCustomerOpenDebits query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<CustomerOpenItemDto>>(query, cancellationToken));

    /// <summary>The refund grid: the customer's open advances, on-account receipts and credit notes in the user's branches.</summary>
    [HttpGet("open-credits")]
    [HasPermission(SalesPermissions.ReceiptView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CustomerOpenItemDto>>>> OpenCredits([FromQuery] GetCustomerOpenCredits query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<CustomerOpenItemDto>>(query, cancellationToken));

    /// <summary>The customer's credit limit, exposure and the company's limit action (invoice drawer).</summary>
    [HttpGet("credit-status")]
    [HasPermission(SalesPermissions.InvoiceView)]
    public async Task<ActionResult<ApiResponse<CustomerCreditStatusDto>>> CreditStatus([FromQuery] GetCustomerCreditStatus query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CustomerCreditStatusDto>(query, cancellationToken));
}
