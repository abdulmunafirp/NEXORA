using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Stock;
using Nexora.Inventory.Domain.Stock;
using Wolverine;

namespace Nexora.Inventory.Api.Controllers;

/// <summary>Body of <c>PUT /stock/{type}/{id}</c>: the whole draft and the row version the client read.</summary>
public sealed record UpdateStockDocumentRequest(StockDocumentInput Document, uint RowVersion);

/// <summary>Body of the state changes (post, submit, dispatch, receive, cancel, close).</summary>
public sealed record StockVersionRequest(uint RowVersion);

/// <summary>Body of <c>POST /stock/counts/{id}/scan</c>.</summary>
public sealed record ScanRequest(string TagNo);

/// <summary>Body of <c>POST /stock/counts/{id}/lots</c>.</summary>
public sealed record CountLotRequest(Guid LotId, decimal CountedGrossWeight);

/// <summary>
/// Stock documents of the active company (StockManagement.md §1.5–§1.11). One route group per type, each with its permission
/// (Phase4_C4_Task_Plan.md §2.6); reads and previews need <c>inventory.stock.view</c>. Adjustments and melts are submitted to
/// Workflow and post when approved; transfers between branches are dispatched and received by the target branch.
/// </summary>
[Route("api/v1/inventory/stock")]
public sealed class StockDocumentsController(IMessageBus bus) : ApiControllerBase
{
    // ---- Receipts (opening stock) ------------------------------------------------------------------------------------

    [HttpGet("receipts")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<PagedResult<StockDocumentSummaryDto>>>> Receipts([FromQuery] DocumentListQuery query, CancellationToken cancellationToken) =>
        ListAsync(StockDocumentTypes.Receipt, query, cancellationToken);

    [HttpGet("receipts/{id:guid}")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> Receipt(Guid id, CancellationToken cancellationToken) => GetAsync(StockDocumentTypes.Receipt, id, cancellationToken);

    [HttpPost("receipts")]
    [HasPermission(InventoryPermissions.ReceiptCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CreateReceipt(StockDocumentInput document, CancellationToken cancellationToken) =>
        CreateAsync(StockDocumentTypes.Receipt, "receipts", document, cancellationToken);

    [HttpPut("receipts/{id:guid}")]
    [HasPermission(InventoryPermissions.ReceiptCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> UpdateReceipt(Guid id, UpdateStockDocumentRequest request, CancellationToken cancellationToken) =>
        UpdateAsync(StockDocumentTypes.Receipt, id, request, cancellationToken);

    [HttpPost("receipts/{id:guid}/cancel")]
    [HasPermission(InventoryPermissions.ReceiptCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CancelReceipt(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        CancelAsync(StockDocumentTypes.Receipt, id, request, cancellationToken);

    [HttpPost("receipts/{id:guid}/post")]
    [HasPermission(InventoryPermissions.ReceiptCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> PostReceipt(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        PostAsync(StockDocumentTypes.Receipt, id, request, cancellationToken);

    [HttpPost("receipts/preview")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockPreviewDto>>> PreviewReceipt(StockDocumentInput document, CancellationToken cancellationToken) =>
        PreviewAsync(StockDocumentTypes.Receipt, document, cancellationToken);

    // ---- Tagging ------------------------------------------------------------------------------------------------------

    [HttpGet("taggings")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<PagedResult<StockDocumentSummaryDto>>>> Taggings([FromQuery] DocumentListQuery query, CancellationToken cancellationToken) =>
        ListAsync(StockDocumentTypes.Tagging, query, cancellationToken);

    [HttpGet("taggings/{id:guid}")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> Tagging(Guid id, CancellationToken cancellationToken) => GetAsync(StockDocumentTypes.Tagging, id, cancellationToken);

    [HttpPost("taggings")]
    [HasPermission(InventoryPermissions.TagCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CreateTagging(StockDocumentInput document, CancellationToken cancellationToken) =>
        CreateAsync(StockDocumentTypes.Tagging, "taggings", document, cancellationToken);

    [HttpPut("taggings/{id:guid}")]
    [HasPermission(InventoryPermissions.TagCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> UpdateTagging(Guid id, UpdateStockDocumentRequest request, CancellationToken cancellationToken) =>
        UpdateAsync(StockDocumentTypes.Tagging, id, request, cancellationToken);

    [HttpPost("taggings/{id:guid}/cancel")]
    [HasPermission(InventoryPermissions.TagCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CancelTagging(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        CancelAsync(StockDocumentTypes.Tagging, id, request, cancellationToken);

    [HttpPost("taggings/{id:guid}/post")]
    [HasPermission(InventoryPermissions.TagCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> PostTagging(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        PostAsync(StockDocumentTypes.Tagging, id, request, cancellationToken);

    [HttpPost("taggings/preview")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockPreviewDto>>> PreviewTagging(StockDocumentInput document, CancellationToken cancellationToken) =>
        PreviewAsync(StockDocumentTypes.Tagging, document, cancellationToken);

    // ---- Transfers ----------------------------------------------------------------------------------------------------

    /// <summary>Transfers of the user's branches; <c>incomingOnly=true</c> lists transfers dispatched to them.</summary>
    [HttpGet("transfers")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<PagedResult<StockDocumentSummaryDto>>>> Transfers([FromQuery] DocumentListQuery query, CancellationToken cancellationToken) =>
        ListAsync(StockDocumentTypes.Transfer, query, cancellationToken);

    [HttpGet("transfers/{id:guid}")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> Transfer(Guid id, CancellationToken cancellationToken) => GetAsync(StockDocumentTypes.Transfer, id, cancellationToken);

    [HttpPost("transfers")]
    [HasPermission(InventoryPermissions.TransferCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CreateTransfer(StockDocumentInput document, CancellationToken cancellationToken) =>
        CreateAsync(StockDocumentTypes.Transfer, "transfers", document, cancellationToken);

    [HttpPut("transfers/{id:guid}")]
    [HasPermission(InventoryPermissions.TransferCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> UpdateTransfer(Guid id, UpdateStockDocumentRequest request, CancellationToken cancellationToken) =>
        UpdateAsync(StockDocumentTypes.Transfer, id, request, cancellationToken);

    [HttpPost("transfers/{id:guid}/cancel")]
    [HasPermission(InventoryPermissions.TransferCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CancelTransfer(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        CancelAsync(StockDocumentTypes.Transfer, id, request, cancellationToken);

    /// <summary>Within a branch the transfer posts; to another branch it is dispatched (pieces in transit).</summary>
    [HttpPost("transfers/{id:guid}/dispatch")]
    [HasPermission(InventoryPermissions.TransferCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> DispatchTransfer(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        PostAsync(StockDocumentTypes.Transfer, id, request, cancellationToken);

    [HttpPost("transfers/{id:guid}/receive")]
    [HasPermission(InventoryPermissions.TransferReceive)]
    public async Task<ActionResult<ApiResponse<StockDocumentDto>>> ReceiveTransfer(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockDocumentDto>(new ReceiveStockTransfer(id, request.RowVersion), cancellationToken));

    [HttpPost("transfers/preview")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockPreviewDto>>> PreviewTransfer(StockDocumentInput document, CancellationToken cancellationToken) =>
        PreviewAsync(StockDocumentTypes.Transfer, document, cancellationToken);

    // ---- Adjustments --------------------------------------------------------------------------------------------------

    [HttpGet("adjustments")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<PagedResult<StockDocumentSummaryDto>>>> Adjustments([FromQuery] DocumentListQuery query, CancellationToken cancellationToken) =>
        ListAsync(StockDocumentTypes.Adjustment, query, cancellationToken);

    [HttpGet("adjustments/{id:guid}")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> Adjustment(Guid id, CancellationToken cancellationToken) =>
        GetAsync(StockDocumentTypes.Adjustment, id, cancellationToken);

    [HttpPost("adjustments")]
    [HasPermission(InventoryPermissions.AdjustmentCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CreateAdjustment(StockDocumentInput document, CancellationToken cancellationToken) =>
        CreateAsync(StockDocumentTypes.Adjustment, "adjustments", document, cancellationToken);

    [HttpPut("adjustments/{id:guid}")]
    [HasPermission(InventoryPermissions.AdjustmentCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> UpdateAdjustment(Guid id, UpdateStockDocumentRequest request, CancellationToken cancellationToken) =>
        UpdateAsync(StockDocumentTypes.Adjustment, id, request, cancellationToken);

    [HttpPost("adjustments/{id:guid}/cancel")]
    [HasPermission(InventoryPermissions.AdjustmentCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CancelAdjustment(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        CancelAsync(StockDocumentTypes.Adjustment, id, request, cancellationToken);

    /// <summary>Values the adjustment and submits it to Workflow; it posts when approved.</summary>
    [HttpPost("adjustments/{id:guid}/submit")]
    [HasPermission(InventoryPermissions.AdjustmentPost)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> SubmitAdjustment(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        PostAsync(StockDocumentTypes.Adjustment, id, request, cancellationToken);

    [HttpPost("adjustments/preview")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockPreviewDto>>> PreviewAdjustment(StockDocumentInput document, CancellationToken cancellationToken) =>
        PreviewAsync(StockDocumentTypes.Adjustment, document, cancellationToken);

    // ---- Melts --------------------------------------------------------------------------------------------------------

    [HttpGet("melts")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<PagedResult<StockDocumentSummaryDto>>>> Melts([FromQuery] DocumentListQuery query, CancellationToken cancellationToken) =>
        ListAsync(StockDocumentTypes.Melt, query, cancellationToken);

    [HttpGet("melts/{id:guid}")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> Melt(Guid id, CancellationToken cancellationToken) => GetAsync(StockDocumentTypes.Melt, id, cancellationToken);

    [HttpPost("melts")]
    [HasPermission(InventoryPermissions.MeltCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CreateMelt(StockDocumentInput document, CancellationToken cancellationToken) =>
        CreateAsync(StockDocumentTypes.Melt, "melts", document, cancellationToken);

    [HttpPut("melts/{id:guid}")]
    [HasPermission(InventoryPermissions.MeltCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> UpdateMelt(Guid id, UpdateStockDocumentRequest request, CancellationToken cancellationToken) =>
        UpdateAsync(StockDocumentTypes.Melt, id, request, cancellationToken);

    [HttpPost("melts/{id:guid}/cancel")]
    [HasPermission(InventoryPermissions.MeltCreate)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CancelMelt(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        CancelAsync(StockDocumentTypes.Melt, id, request, cancellationToken);

    [HttpPost("melts/{id:guid}/submit")]
    [HasPermission(InventoryPermissions.MeltPost)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> SubmitMelt(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        PostAsync(StockDocumentTypes.Melt, id, request, cancellationToken);

    [HttpPost("melts/preview")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockPreviewDto>>> PreviewMelt(StockDocumentInput document, CancellationToken cancellationToken) =>
        PreviewAsync(StockDocumentTypes.Melt, document, cancellationToken);

    // ---- Counts -------------------------------------------------------------------------------------------------------

    [HttpGet("counts")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<PagedResult<StockDocumentSummaryDto>>>> Counts([FromQuery] DocumentListQuery query, CancellationToken cancellationToken) =>
        ListAsync(StockDocumentTypes.Count, query, cancellationToken);

    [HttpGet("counts/{id:guid}")]
    [HasPermission(InventoryPermissions.StockView)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> Count(Guid id, CancellationToken cancellationToken) => GetAsync(StockDocumentTypes.Count, id, cancellationToken);

    /// <summary>Opens a count of one location (<c>sourceLocationId</c>; one open count per location).</summary>
    [HttpPost("counts")]
    [HasPermission(InventoryPermissions.CountManage)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> OpenCount(StockDocumentInput document, CancellationToken cancellationToken) =>
        CreateAsync(StockDocumentTypes.Count, "counts", document, cancellationToken);

    [HttpPost("counts/{id:guid}/scan")]
    [HasPermission(InventoryPermissions.CountManage)]
    public async Task<ActionResult<ApiResponse<CountScanResultDto>>> Scan(Guid id, ScanRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CountScanResultDto>(new ScanCount(id, request.TagNo), cancellationToken));

    [HttpPost("counts/{id:guid}/lots")]
    [HasPermission(InventoryPermissions.CountManage)]
    public async Task<ActionResult<ApiResponse<StockDocumentDto>>> CountLot(Guid id, CountLotRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockDocumentDto>(new CountLot(id, request.LotId, request.CountedGrossWeight), cancellationToken));

    /// <summary>Closes the count; variances become a draft adjustment linked to it.</summary>
    [HttpPost("counts/{id:guid}/close")]
    [HasPermission(InventoryPermissions.CountManage)]
    public async Task<ActionResult<ApiResponse<CountCloseResultDto>>> CloseCount(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CountCloseResultDto>(new CloseCount(id, request.RowVersion), cancellationToken));

    [HttpPost("counts/{id:guid}/cancel")]
    [HasPermission(InventoryPermissions.CountManage)]
    public Task<ActionResult<ApiResponse<StockDocumentDto>>> CancelCount(Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        CancelAsync(StockDocumentTypes.Count, id, request, cancellationToken);

    // ---- Shared -------------------------------------------------------------------------------------------------------

    [HttpGet("{type}/export")]
    [HasPermission(InventoryPermissions.StockExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<StockDocumentSummaryDto>>>> Export(string type, [FromQuery] string? status, [FromQuery] Guid? unitId,
        CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<StockDocumentSummaryDto>>(new ExportStockDocuments(TypeOf(type), status, unitId), cancellationToken));

    private async Task<ActionResult<ApiResponse<PagedResult<StockDocumentSummaryDto>>>> ListAsync(string type, DocumentListQuery query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<StockDocumentSummaryDto>>(
            new ListStockDocuments(type, query.Status, query.UnitId, query.IncomingOnly, query.PageNumber, query.PageSize), cancellationToken));

    private async Task<ActionResult<ApiResponse<StockDocumentDto>>> GetAsync(string type, Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockDocumentDto>(new GetStockDocument(type, id), cancellationToken));

    private async Task<ActionResult<ApiResponse<StockDocumentDto>>> CreateAsync(string type, string route, StockDocumentInput document, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<StockDocumentDto>(new CreateStockDocument(type, document), cancellationToken);
        return CreatedResponse($"/api/v1/inventory/stock/{route}/{result.Id}", result);
    }

    private async Task<ActionResult<ApiResponse<StockDocumentDto>>> UpdateAsync(string type, Guid id, UpdateStockDocumentRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockDocumentDto>(new UpdateStockDocument(type, id, request.Document, request.RowVersion), cancellationToken));

    private async Task<ActionResult<ApiResponse<StockDocumentDto>>> CancelAsync(string type, Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockDocumentDto>(new CancelStockDocument(type, id, request.RowVersion), cancellationToken));

    private async Task<ActionResult<ApiResponse<StockDocumentDto>>> PostAsync(string type, Guid id, StockVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockDocumentDto>(new PostStockDocument(type, id, request.RowVersion), cancellationToken));

    private async Task<ActionResult<ApiResponse<StockPreviewDto>>> PreviewAsync(string type, StockDocumentInput document, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockPreviewDto>(new PreviewStockDocument(type, document), cancellationToken));

    private static string TypeOf(string route) => route switch
    {
        "receipts" => StockDocumentTypes.Receipt,
        "taggings" => StockDocumentTypes.Tagging,
        "transfers" => StockDocumentTypes.Transfer,
        "adjustments" => StockDocumentTypes.Adjustment,
        "melts" => StockDocumentTypes.Melt,
        "counts" => StockDocumentTypes.Count,
        _ => throw new Nexora.BuildingBlocks.Application.Exceptions.NotFoundException("Document type", route),
    };
}

/// <summary>Filters and page of the document lists.</summary>
public sealed record DocumentListQuery(string? Status = null, Guid? UnitId = null, bool IncomingOnly = false, int PageNumber = 1, int PageSize = 25);
