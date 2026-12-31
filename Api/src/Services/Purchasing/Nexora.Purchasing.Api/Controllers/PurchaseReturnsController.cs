using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Application.Returns;
using Wolverine;

namespace Nexora.Purchasing.Api.Controllers;

/// <summary>Body of <c>PUT /returns/{id}</c>: the whole draft and the row version the client read.</summary>
public sealed record UpdateReturnRequest(ReturnInput Return, uint RowVersion);

/// <summary>Body of the return state changes (cancel, post, retry stock issue).</summary>
public sealed record ReturnVersionRequest(uint RowVersion);

/// <summary>
/// Purchase returns / debit notes of the active company (SupplierBills.md §2): drafts against a posted bill, preview, cancel, posting
/// (submitted to Workflow, posted when approved; Inventory issues the stock, the Accounting Engine posts the debit note), lists, detail,
/// export, what a bill can still return and <i>Retry stock issue</i>. Returns follow the user's branch scope.
/// </summary>
[Route("api/v1/purchasing/returns")]
public sealed class PurchaseReturnsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(PurchasingPermissions.ReturnView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ReturnSummaryDto>>>> List([FromQuery] ListReturns query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<ReturnSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(PurchasingPermissions.ReturnExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<ReturnSummaryDto>>>> Export([FromQuery] ExportReturns query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<ReturnSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(PurchasingPermissions.ReturnView)]
    public async Task<ActionResult<ApiResponse<ReturnDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReturnDto>(new GetReturn(id), cancellationToken));

    /// <summary>What a bill can still return per line (live returns deducted), the lots' open weight and the bill's returns.</summary>
    [HttpGet("~/api/v1/purchasing/bills/{billId:guid}/returnable")]
    [HasPermission(PurchasingPermissions.ReturnView)]
    public async Task<ActionResult<ApiResponse<ReturnableBillDto>>> Returnable(Guid billId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReturnableBillDto>(new GetReturnableBill(billId), cancellationToken));

    [HttpPost]
    [HasPermission(PurchasingPermissions.ReturnCreate)]
    public async Task<ActionResult<ApiResponse<ReturnDto>>> Create(ReturnInput @return, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<ReturnDto>(new CreateReturn(@return), cancellationToken);
        return CreatedResponse($"/api/v1/purchasing/returns/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(PurchasingPermissions.ReturnCreate)]
    public async Task<ActionResult<ApiResponse<ReturnDto>>> Update(Guid id, UpdateReturnRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReturnDto>(new UpdateReturn(id, request.Return, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(PurchasingPermissions.ReturnCreate)]
    public async Task<ActionResult<ApiResponse<ReturnDto>>> Cancel(Guid id, ReturnVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReturnDto>(new CancelReturn(id, request.RowVersion), cancellationToken));

    /// <summary>Re-checks the draft and submits it for approval; it posts (number, stock issue, debit note) when the approval completes.</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(PurchasingPermissions.ReturnPost)]
    public async Task<ActionResult<ApiResponse<ReturnDto>>> Post(Guid id, ReturnVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReturnDto>(new PostReturn(id, request.RowVersion), cancellationToken));

    /// <summary><i>Retry stock issue</i> of a posted return whose stock issue Inventory refused.</summary>
    [HttpPost("{id:guid}/retry-stock")]
    [HasPermission(PurchasingPermissions.ReturnPost)]
    public async Task<ActionResult<ApiResponse<ReturnDto>>> RetryStock(Guid id, ReturnVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReturnDto>(new RetryReturnStock(id, request.RowVersion), cancellationToken));

    /// <summary>Lines, tax shares and totals of the return as entered; nothing is saved.</summary>
    [HttpPost("preview")]
    [HasPermission(PurchasingPermissions.ReturnView)]
    public async Task<ActionResult<ApiResponse<ReturnPreviewDto>>> Preview(ReturnInput @return, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReturnPreviewDto>(new PreviewReturn(@return), cancellationToken));
}
