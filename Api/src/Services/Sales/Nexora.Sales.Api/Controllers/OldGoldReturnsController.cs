using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Sales.Application;
using Nexora.Sales.Application.OldGold;
using Wolverine;

namespace Nexora.Sales.Api.Controllers;

/// <summary>Body of <c>PUT /old-gold/returns/{id}</c>.</summary>
public sealed record UpdateOldGoldReturnRequest(OldGoldReturnInput Return, uint RowVersion);

/// <summary>Old-gold balance returns of the active company (OldGoldExchange.md §3, §5, C14b); branch scope applies.</summary>
[Route("api/v1/sales/old-gold/returns")]
public sealed class OldGoldReturnsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(SalesPermissions.OldGoldView)]
    public async Task<ActionResult<ApiResponse<PagedResult<OldGoldReturnSummaryDto>>>> List([FromQuery] ListOldGoldReturns query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PagedResult<OldGoldReturnSummaryDto>>(query, cancellationToken));

    [HttpGet("export")]
    [HasPermission(SalesPermissions.OldGoldExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<OldGoldReturnSummaryDto>>>> Export([FromQuery] ExportOldGoldReturns query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<OldGoldReturnSummaryDto>>(query, cancellationToken));

    /// <summary>The Return balance drawer's options: the customer's open balances at the branch, accounts and (metal given) the lots that may be given back.</summary>
    [HttpGet("form")]
    [HasPermission(SalesPermissions.OldGoldReturn)]
    public async Task<ActionResult<ApiResponse<OldGoldReturnFormDto>>> Form([FromQuery] GetOldGoldReturnForm query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReturnFormDto>(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(SalesPermissions.OldGoldView)]
    public async Task<ActionResult<ApiResponse<OldGoldReturnDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReturnDto>(new GetOldGoldReturn(id), cancellationToken));

    /// <summary>The data of the return voucher PDF (posted returns only).</summary>
    [HttpGet("{id:guid}/print")]
    [HasPermission(SalesPermissions.OldGoldPrint)]
    public async Task<ActionResult<ApiResponse<OldGoldReturnPrintDto>>> Print(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReturnPrintDto>(new GetOldGoldReturnPrint(id), cancellationToken));

    /// <summary>The balance, fine rate, amount and lot fine as the save computes them; stores nothing.</summary>
    [HttpPost("preview")]
    [HasPermission(SalesPermissions.OldGoldReturn)]
    public async Task<ActionResult<ApiResponse<OldGoldReturnPreviewDto>>> Preview(PreviewOldGoldReturn request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReturnPreviewDto>(request, cancellationToken));

    [HttpPost]
    [HasPermission(SalesPermissions.OldGoldReturn)]
    public async Task<ActionResult<ApiResponse<OldGoldReturnDto>>> Create(OldGoldReturnInput request, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<OldGoldReturnDto>(new CreateOldGoldReturn(request), cancellationToken);
        return CreatedResponse($"/api/v1/sales/old-gold/returns/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(SalesPermissions.OldGoldReturn)]
    public async Task<ActionResult<ApiResponse<OldGoldReturnDto>>> Update(Guid id, UpdateOldGoldReturnRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReturnDto>(new UpdateOldGoldReturn(id, request.Return, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(SalesPermissions.OldGoldReturn)]
    public async Task<ActionResult<ApiResponse<OldGoldReturnDto>>> Cancel(Guid id, OldGoldVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReturnDto>(new CancelOldGoldReturn(id, request.RowVersion), cancellationToken));

    /// <summary>Balance, cash payout, fine rate and lots checked; submitted to Workflow <c>sales.old-gold</c> (kind Return); the approval numbers (<c>OGR/…</c>) and posts it.</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(SalesPermissions.OldGoldReturn)]
    public async Task<ActionResult<ApiResponse<OldGoldReturnDto>>> Post(Guid id, OldGoldVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReturnDto>(new PostOldGoldReturn(id, request.RowVersion), cancellationToken));

    /// <summary>Asks Inventory again to issue the lots after a refusal.</summary>
    [HttpPost("{id:guid}/retry-stock")]
    [HasPermission(SalesPermissions.OldGoldReturn)]
    public async Task<ActionResult<ApiResponse<OldGoldReturnDto>>> RetryStock(Guid id, OldGoldVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OldGoldReturnDto>(new RetryOldGoldReturnStock(id, request.RowVersion), cancellationToken));
}
