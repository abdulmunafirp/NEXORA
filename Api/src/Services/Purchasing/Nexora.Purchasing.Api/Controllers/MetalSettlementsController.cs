using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Application.JobWork;
using Wolverine;

namespace Nexora.Purchasing.Api.Controllers;

/// <summary>Body of <c>PUT /metal-settlements/{id}</c>.</summary>
public sealed record UpdateMetalSettlementRequest(MetalSettlementInput Settlement, uint RowVersion);

/// <summary>
/// Fine-gold settlements (KarigarJobWork.md §2.1): metal owed to a karigar settled with bullion lots; <i>Post</i> submits to Workflow (type
/// <c>purchasing.metal-settlement</c>), the approval posts it, Inventory gives the metal and the journal follows.
/// </summary>
[Route("api/v1/purchasing/metal-settlements")]
public sealed class MetalSettlementsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(PurchasingPermissions.MetalView)]
    public async Task<ActionResult<ApiResponse<PagedResult<MetalSettlementSummaryDto>>>> List([FromQuery] ListMetalSettlements query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<MetalSettlementSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(PurchasingPermissions.MetalExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<MetalSettlementSummaryDto>>>> Export([FromQuery] ExportMetalSettlements query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<MetalSettlementSummaryDto>>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(PurchasingPermissions.MetalView)]
    public async Task<ActionResult<ApiResponse<MetalSettlementDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalSettlementDto>(new GetMetalSettlement(id), cancellationToken));

    [HttpPost]
    [HasPermission(PurchasingPermissions.MetalSettle)]
    public async Task<ActionResult<ApiResponse<MetalSettlementDto>>> Create(MetalSettlementInput settlement, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<MetalSettlementDto>(new CreateMetalSettlement(settlement), cancellationToken);
        return CreatedResponse($"/api/v1/purchasing/metal-settlements/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(PurchasingPermissions.MetalSettle)]
    public async Task<ActionResult<ApiResponse<MetalSettlementDto>>> Update(Guid id, UpdateMetalSettlementRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalSettlementDto>(new UpdateMetalSettlement(id, request.Settlement, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(PurchasingPermissions.MetalSettle)]
    public async Task<ActionResult<ApiResponse<MetalSettlementDto>>> Cancel(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalSettlementDto>(new CancelMetalSettlement(id, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/post")]
    [HasPermission(PurchasingPermissions.MetalSettle)]
    public async Task<ActionResult<ApiResponse<MetalSettlementDto>>> Post(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalSettlementDto>(new PostMetalSettlement(id, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/retry-stock")]
    [HasPermission(PurchasingPermissions.MetalSettle)]
    public async Task<ActionResult<ApiResponse<MetalSettlementDto>>> RetryStock(Guid id, JobWorkVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalSettlementDto>(new RetryMetalSettlementStock(id, request.RowVersion), cancellationToken));

    [HttpPost("preview")]
    [HasPermission(PurchasingPermissions.MetalView)]
    public async Task<ActionResult<ApiResponse<SettlementPreviewDto>>> Preview(MetalSettlementInput settlement, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SettlementPreviewDto>(new PreviewMetalSettlement(settlement), cancellationToken));

    /// <summary>Open metal lots of the branch and metal that can settle owed metal.</summary>
    [HttpGet("form/settlement-lots")]
    [HasPermission(PurchasingPermissions.MetalView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<KarigarLotOptionDto>>>> Lots([FromQuery] Guid unitId, [FromQuery] Guid metalId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<KarigarLotOptionDto>>(new GetSettlementLots(unitId, metalId), cancellationToken));
}
