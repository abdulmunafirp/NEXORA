using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Masters;
using Nexora.Inventory.Application.Rates;
using Wolverine;

namespace Nexora.Inventory.Api.Controllers;

/// <summary>
/// Daily board rates of the active company (BoardRates.md §1.1–§1.3). Entry: <c>inventory.rate.configure</c>; preview,
/// today's grid, history, rate at a time and stored locks: <c>inventory.rate.view</c>. The browser never derives a rate.
/// </summary>
[Route("api/v1/inventory")]
public sealed class BoardRatesController(IMessageBus bus) : ApiControllerBase
{
    [HttpPost("board-rates")]
    [HasPermission(InventoryPermissions.RateConfigure)]
    public async Task<ActionResult<ApiResponse<RateEntryResultDto>>> Enter(EnterBoardRates command, CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<RateEntryResultDto>(command, cancellationToken);
        return CreatedResponse($"/api/v1/inventory/board-rates?entryId={result.EntryId}", result);
    }

    /// <summary>The rows an entry would store (derived purities included), without saving.</summary>
    [HttpPost("board-rates/preview")]
    [HasPermission(InventoryPermissions.RateView)]
    public async Task<ActionResult<ApiResponse<RateEntryResultDto>>> Preview(PreviewBoardRates query, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RateEntryResultDto>(query, cancellationToken));

    /// <summary>The grid metal × purity with the rate in force now, or at the end of <paramref name="date"/>.</summary>
    [HttpGet("board-rates/today")]
    [HasPermission(InventoryPermissions.RateView)]
    public async Task<ActionResult<ApiResponse<TodayRatesDto>>> Today([FromQuery] DateOnly? date, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TodayRatesDto>(new GetTodayRates(date), cancellationToken));

    [HttpGet("board-rates")]
    [HasPermission(InventoryPermissions.RateView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BoardRateDto>>>> History(
        [FromQuery] Guid? metalId, [FromQuery] Guid? purityId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int limit = 1000,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<BoardRateDto>>(new ListRateHistory(metalId, purityId, from, to, limit), cancellationToken));

    [HttpGet("board-rates/export")]
    [HasPermission(InventoryPermissions.RateView)]
    public async Task<ActionResult<ApiResponse<ExportResult<BoardRateDto>>>> Export(
        [FromQuery] Guid? metalId, [FromQuery] Guid? purityId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<BoardRateDto>>(new ExportRateHistory(metalId, purityId, from, to), cancellationToken));

    /// <summary>The rate in force for a purity at a time (default now); none → 422 <c>rate.missing</c>.</summary>
    [HttpGet("board-rates/rate")]
    [HasPermission(InventoryPermissions.RateView)]
    public async Task<ActionResult<ApiResponse<RateAtDto>>> RateAt([FromQuery] Guid purityId, [FromQuery] DateTimeOffset? at, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RateAtDto>(new GetRateAt(purityId, at), cancellationToken));

    [HttpGet("rate-locks/{id:guid}")]
    [HasPermission(InventoryPermissions.RateView)]
    public async Task<ActionResult<ApiResponse<RateLockDto>>> Lock(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RateLockDto>(new GetRateLock(id), cancellationToken));
}

/// <summary>Body of the test lock: purity, time and owner.</summary>
public sealed record TestLockRequest(Guid PurityId, DateTimeOffset At, string OwnerType, Guid OwnerId);

/// <summary>
/// Development-only hook of the runtime tests (BR-07): takes a rate lock for the session's company through the same command
/// as <c>RateService.LockRate</c> (whose callers – Sales, C8 – do not exist yet). Answers 404 unless <c>Harness:Enabled</c> is
/// true and the environment is Development (the Development gateway route <c>/api/v1/inventory/{everything}</c> reaches it too;
/// the tests call the service directly).
/// </summary>
[Route("api/v1/inventory/test")]
public sealed class RateLockHarnessController(IMessageBus bus, ICurrentUser currentUser, IConfiguration configuration, IWebHostEnvironment environment) : ApiControllerBase
{
    [HttpPost("rate-locks")]
    [HasPermission(InventoryPermissions.RateConfigure)]
    public async Task<IActionResult> LockRate(TestLockRequest request, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Harness:Enabled") || !environment.IsDevelopment() || currentUser.OrganizationId is not { } organizationId)
        {
            return NotFound();
        }

        var command = new LockRate(organizationId, request.PurityId, request.At, request.OwnerType, request.OwnerId);
        return Ok(ApiResponse.Ok(await bus.InvokeAsync<RateLockDto>(command, cancellationToken)));
    }
}
