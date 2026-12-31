using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Masters;
using Nexora.Inventory.Application.Stock;
using Wolverine;

namespace Nexora.Inventory.Api.Controllers;

/// <summary>Body of <c>PUT /stock/pieces/{id}/huid</c>.</summary>
public sealed record SetHuidRequest(string? Huid, DateOnly? HallmarkedOn, uint RowVersion);

/// <summary>Body of <c>POST /stock/pieces/labels</c>: the pieces whose tag labels are printed (in this order).</summary>
public sealed record LabelsRequest(IReadOnlyList<Guid> PieceIds);

/// <summary>
/// Pieces, lots, the stock summary, metal pools, labels and the line-grid options of the active company (StockManagement.md §1.2–§1.4,
/// §1.11). Reads: <c>inventory.stock.view</c> (branch scope applies); exports: <c>inventory.stock.export</c>; labels:
/// <c>inventory.tag.print</c>; HUID: <c>inventory.tag.create</c>. Cost fields are null without <c>inventory.cost.view</c>.
/// </summary>
[Route("api/v1/inventory/stock")]
public sealed class StockController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("pieces")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<PagedResult<StockPieceDto>>>> Pieces([FromQuery] ListStockPieces query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<StockPieceDto>>(query, cancellationToken));

    [HttpGet("pieces/{id:guid}")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<StockPieceDetailDto>>> Piece(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockPieceDetailDto>(new GetStockPiece(id), cancellationToken));

    /// <summary>A piece by its tag number (scanner input; compared ignoring case).</summary>
    [HttpGet("pieces/by-tag/{tagNo}")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<StockPieceDetailDto>>> PieceByTag(string tagNo, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockPieceDetailDto>(new GetStockPieceByTag(tagNo), cancellationToken));

    [HttpPut("pieces/{id:guid}/huid")]
    [HasPermission(InventoryPermissions.TagCreate)]
    public async Task<ActionResult<ApiResponse<StockPieceDto>>> SetHuid(Guid id, SetHuidRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockPieceDto>(new SetPieceHuid(id, request.Huid, request.HallmarkedOn, request.RowVersion), cancellationToken));

    [HttpGet("pieces/export")]
    [HasPermission(InventoryPermissions.StockExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<StockPieceDto>>>> ExportPieces([FromQuery] ExportStockPieces query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<StockPieceDto>>(query, cancellationToken));

    [HttpGet("lots")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<PagedResult<StockLotDto>>>> Lots([FromQuery] ListStockLots query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<StockLotDto>>(query, cancellationToken));

    [HttpGet("lots/{id:guid}")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<StockLotDetailDto>>> Lot(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockLotDetailDto>(new GetStockLot(id), cancellationToken));

    [HttpGet("lots/export")]
    [HasPermission(InventoryPermissions.StockExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<StockLotDto>>>> ExportLots([FromQuery] ExportStockLots query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<StockLotDto>>(query, cancellationToken));

    [HttpGet("summary")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<StockSummaryDto>>>> Summary([FromQuery] Guid? unitId, [FromQuery] Guid? locationId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<StockSummaryDto>>(new GetStockSummary(unitId, locationId), cancellationToken));

    [HttpGet("summary/export")]
    [HasPermission(InventoryPermissions.StockExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<StockSummaryDto>>>> ExportSummary([FromQuery] Guid? unitId, [FromQuery] Guid? locationId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<StockSummaryDto>>(new ExportStockSummary(unitId, locationId), cancellationToken));

    [HttpGet("pools")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<StockPoolDto>>>> Pools(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<StockPoolDto>>(new GetStockPools(), cancellationToken));

    [HttpPost("pieces/labels")]
    [HasPermission(InventoryPermissions.TagPrint)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<StockLabelDto>>>> Labels(LabelsRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<StockLabelDto>>(new GetStockLabels(request.PieceIds ?? []), cancellationToken));

    /// <summary>The company and the branches the user may work in (branch of a stock document; stock users need no masters permission).</summary>
    [HttpGet("form/units")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<UnitOptionDto>>>> Units(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<UnitOptionDto>>(new GetUnitOptions(), cancellationToken));

    /// <summary>Metals, purities, categories and the branch's locations for the line grids.</summary>
    [HttpGet("form/options")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<ActionResult<ApiResponse<StockFormOptionsDto>>> FormOptions([FromQuery] Guid unitId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StockFormOptionsDto>(new GetStockFormOptions(unitId), cancellationToken));
}

/// <summary>Body of the test reservation: pieces (ids or tag nos), the owner and whether it expires.</summary>
public sealed record TestReserveRequest(string OwnerType, Guid OwnerId, IReadOnlyList<Guid>? PieceIds, IReadOnlyList<string>? TagNos, bool Expires);

/// <summary>Body of the test karigar consumption: the branch, karigar, metal and fine weight to take.</summary>
public sealed record TestKarigarConsumeRequest(Guid UnitId, Guid PartyId, Guid MetalId, decimal Fine);

/// <summary>Body of the test release (all the owner's pieces when no ids).</summary>
public sealed record TestReleaseRequest(string OwnerType, Guid OwnerId, IReadOnlyList<Guid>? PieceIds);

/// <summary>
/// Development-only hook of the runtime tests (ST-05): reserves and releases pieces for the session's company through the same
/// commands as <c>StockService.Reserve / Release</c> (whose first caller – Sales, C9 – does not exist yet). Answers 404 unless
/// <c>Harness:Enabled</c> is true and the environment is Development.
/// </summary>
[Route("api/v1/inventory/test")]
public sealed class StockReservationHarnessController(IMessageBus bus, ICurrentUser currentUser, IConfiguration configuration, IWebHostEnvironment environment)
    : ApiControllerBase
{
    [HttpPost("reservations")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<IActionResult> Reserve(TestReserveRequest request, CancellationToken cancellationToken)
    {
        if (!Enabled() || currentUser.OrganizationId is not { } organizationId)
        {
            return NotFound();
        }

        var command = new ReserveStock(organizationId, request.OwnerType, request.OwnerId, request.PieceIds, request.TagNos, request.Expires);
        return Ok(ApiResponse.Ok(await bus.InvokeAsync<IReadOnlyList<StockPieceFacts>>(command, cancellationToken)));
    }

    [HttpPost("reservations/release")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<IActionResult> Release(TestReleaseRequest request, CancellationToken cancellationToken)
    {
        if (!Enabled() || currentUser.OrganizationId is not { } organizationId)
        {
            return NotFound();
        }

        var command = new ReleaseStock(organizationId, request.OwnerType, request.OwnerId, request.PieceIds);
        return Ok(ApiResponse.Ok(await bus.InvokeAsync<ReleaseStockResult>(command, cancellationToken)));
    }

    /// <summary>JW-07 / MS-05: takes karigar metal out of the karigar's lots (see <c>ConsumeKarigarMetalForTest</c>).</summary>
    [HttpPost("karigar-consume")]
    [HasPermission(InventoryPermissions.StockView)]
    public async Task<IActionResult> ConsumeKarigar(TestKarigarConsumeRequest request, CancellationToken cancellationToken)
    {
        if (!Enabled() || currentUser.OrganizationId is not { } organizationId)
        {
            return NotFound();
        }

        var command = new ConsumeKarigarMetalForTest(organizationId, request.UnitId, request.PartyId, request.MetalId, request.Fine);
        return Ok(ApiResponse.Ok(await bus.InvokeAsync<decimal>(command, cancellationToken)));
    }

    private bool Enabled() => configuration.GetValue<bool>("Harness:Enabled") && environment.IsDevelopment();
}
