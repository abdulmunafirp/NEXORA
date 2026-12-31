using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.JobWork;
using Nexora.Purchasing.Application.Payments;
using Wolverine;

namespace Nexora.Purchasing.Api.Controllers;

/// <summary>Body of <c>PUT /payments/{id}</c>: the whole draft and the row version the client read.</summary>
public sealed record UpdatePaymentRequest(PaymentInput Payment, uint RowVersion);

/// <summary>Body of the payment state changes (cancel, post).</summary>
public sealed record PaymentVersionRequest(uint RowVersion);

/// <summary>
/// Supplier payments of the active company (SupplierPayments.md §1.1–§1.7): drafts, preview, cancel, posting (submitted to Workflow,
/// posted when approved; the Accounting Engine posts the journal and applies the allocations), lists, detail and export. Payments follow
/// the user's branch scope.
/// </summary>
[Route("api/v1/purchasing/payments")]
public sealed class SupplierPaymentsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(PurchasingPermissions.PaymentView)]
    public async Task<ActionResult<ApiResponse<PagedResult<PaymentSummaryDto>>>> List([FromQuery] ListPayments query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<PaymentSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(PurchasingPermissions.PaymentExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<PaymentSummaryDto>>>> Export([FromQuery] ExportPayments query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<PaymentSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(PurchasingPermissions.PaymentView)]
    public async Task<ActionResult<ApiResponse<PaymentDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PaymentDto>(new GetPayment(id), cancellationToken));

    [HttpPost]
    [HasPermission(PurchasingPermissions.PaymentCreate)]
    public async Task<ActionResult<ApiResponse<PaymentDto>>> Create(PaymentInput payment, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<PaymentDto>(new CreatePayment(payment), cancellationToken);
        return CreatedResponse($"/api/v1/purchasing/payments/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(PurchasingPermissions.PaymentCreate)]
    public async Task<ActionResult<ApiResponse<PaymentDto>>> Update(Guid id, UpdatePaymentRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PaymentDto>(new UpdatePayment(id, request.Payment, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(PurchasingPermissions.PaymentCreate)]
    public async Task<ActionResult<ApiResponse<PaymentDto>>> Cancel(Guid id, PaymentVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PaymentDto>(new CancelPayment(id, request.RowVersion), cancellationToken));

    /// <summary>Re-checks the draft and submits it for approval; it posts (number, journal, allocations) when the approval completes.</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(PurchasingPermissions.PaymentPost)]
    public async Task<ActionResult<ApiResponse<PaymentDto>>> Post(Guid id, PaymentVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PaymentDto>(new PostPayment(id, request.RowVersion), cancellationToken));

    /// <summary>Allocations, early discount and totals of the payment as entered; nothing is saved.</summary>
    [HttpPost("preview")]
    [HasPermission(PurchasingPermissions.PaymentView)]
    public async Task<ActionResult<ApiResponse<PaymentPreviewDto>>> Preview(PaymentInput payment, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PaymentPreviewDto>(new PreviewPayment(payment), cancellationToken));
}

/// <summary>Options of the supplier payment modal: branches and settings, suppliers (search), open items of a supplier and bank / cash accounts.</summary>
[Route("api/v1/purchasing/form")]
public sealed class PaymentFormController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("payment-options")]
    [HasPermission(PurchasingPermissions.PaymentView)]
    public async Task<ActionResult<ApiResponse<PaymentFormOptionsDto>>> Options(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PaymentFormOptionsDto>(new GetPaymentFormOptions(), cancellationToken));

    [HttpGet("payment-suppliers")]
    [HasPermission(PurchasingPermissions.PaymentView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PaymentSupplierOptionDto>>>> Suppliers(
        [FromQuery] string? q, [FromQuery] Guid? unitId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PaymentSupplierOptionDto>>(new SearchPaymentSuppliers(q, unitId), cancellationToken));

    [HttpGet("open-items")]
    [HasPermission(PurchasingPermissions.PaymentView)]
    public async Task<ActionResult<ApiResponse<PartyOpenItemsDto>>> OpenItems([FromQuery] Guid partyId, [FromQuery] Guid unitId, [FromQuery] DateOnly? date,
        CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyOpenItemsDto>(new GetPaymentOpenItems(partyId, unitId, date), cancellationToken));

    [HttpGet("bank-accounts")]
    [HasPermission(PurchasingPermissions.PaymentView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BankAccountOptionDto>>>> BankAccounts([FromQuery] Guid unitId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<BankAccountOptionDto>>(new GetPaymentBankAccounts(unitId), cancellationToken));
}
