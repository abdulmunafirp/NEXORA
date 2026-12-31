using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Application.Bills;
using Wolverine;

namespace Nexora.Purchasing.Api.Controllers;

/// <summary>Body of <c>PUT /bills/{id}</c>: the whole draft and the row version the client read.</summary>
public sealed record UpdateBillRequest(BillInput Bill, uint RowVersion);

/// <summary>Body of the state changes (cancel, post).</summary>
public sealed record BillVersionRequest(uint RowVersion);

/// <summary>
/// Supplier bills of the active company (SupplierBills.md §1.2–§1.11): drafts, preview, cancel, posting (submitted to Workflow,
/// posted when approved), lists, detail and export. Bills follow the user's branch scope.
/// </summary>
[Route("api/v1/purchasing/bills")]
public sealed class SupplierBillsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(PurchasingPermissions.BillView)]
    public async Task<ActionResult<ApiResponse<PagedResult<BillSummaryDto>>>> List([FromQuery] ListBills query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<BillSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(PurchasingPermissions.BillExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<BillSummaryDto>>>> Export([FromQuery] ExportBills query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<BillSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(PurchasingPermissions.BillView)]
    public async Task<ActionResult<ApiResponse<BillDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BillDto>(new GetBill(id), cancellationToken));

    [HttpPost]
    [HasPermission(PurchasingPermissions.BillCreate)]
    public async Task<ActionResult<ApiResponse<BillDto>>> Create(BillInput bill, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<BillDto>(new CreateBill(bill), cancellationToken);
        return CreatedResponse($"/api/v1/purchasing/bills/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(PurchasingPermissions.BillCreate)]
    public async Task<ActionResult<ApiResponse<BillDto>>> Update(Guid id, UpdateBillRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BillDto>(new UpdateBill(id, request.Bill, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(PurchasingPermissions.BillCreate)]
    public async Task<ActionResult<ApiResponse<BillDto>>> Cancel(Guid id, BillVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BillDto>(new CancelBill(id, request.RowVersion), cancellationToken));

    /// <summary>Re-checks the draft and submits it for approval; it posts (number, journal, stock receipt) when the approval completes.</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(PurchasingPermissions.BillPost)]
    public async Task<ActionResult<ApiResponse<BillDto>>> Post(Guid id, BillVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BillDto>(new PostBill(id, request.RowVersion), cancellationToken));

    /// <summary>Weights, GST and totals of the bill as entered; nothing is saved.</summary>
    [HttpPost("preview")]
    [HasPermission(PurchasingPermissions.BillView)]
    public async Task<ActionResult<ApiResponse<BillPreviewDto>>> Preview(BillInput bill, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BillPreviewDto>(new PreviewBill(bill), cancellationToken));
}

/// <summary>Options of the supplier bill drawer: branches, categories, purities, tax codes, suppliers (search) and locations of a branch.</summary>
[Route("api/v1/purchasing/form")]
public sealed class PurchasingFormController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("options")]
    [HasPermission(PurchasingPermissions.BillView)]
    public async Task<ActionResult<ApiResponse<BillFormOptionsDto>>> Options(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BillFormOptionsDto>(new GetBillFormOptions(), cancellationToken));

    [HttpGet("suppliers")]
    [HasPermission(PurchasingPermissions.BillView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SupplierOptionDto>>>> Suppliers([FromQuery] string? q, [FromQuery] Guid? unitId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<SupplierOptionDto>>(new SearchSuppliers(q, unitId), cancellationToken));

    [HttpGet("locations")]
    [HasPermission(PurchasingPermissions.BillView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<LocationOptionDto>>>> Locations([FromQuery] Guid unitId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<LocationOptionDto>>(new GetBillLocations(unitId), cancellationToken));
}
