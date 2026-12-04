using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Controllers;

/// <summary>Body of <c>POST /allocations/{id}/reverse</c>.</summary>
public sealed record ReverseAllocationRequest(string Reason);

/// <summary>
/// Allocations of customer / supplier open items (ReceivablesPayables.md §1.4): a debit and a credit item of one party and
/// control account settle each other; the GL never changes. Reversal keeps the row.
/// </summary>
[Route("api/v1/accounts/allocations")]
public sealed class AllocationsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Allocations of a party or of one open item (reversed ones included), newest first.</summary>
    [HttpGet]
    [HasPermission(EnginePermissions.PartyView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AllocationDto>>>> List([FromQuery] Guid? partyId, [FromQuery] Guid? openItemId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<AllocationDto>>(new ListAllocations(partyId, openItemId), cancellationToken));

    /// <summary>Oldest-due-first pairs that use up the given open item (<c>creditOpenItemId</c> accepted as an alias of <c>openItemId</c>).</summary>
    [HttpGet("suggest")]
    [HasPermission(EnginePermissions.AllocationManage)]
    public async Task<ActionResult<ApiResponse<AllocationSuggestionDto>>> Suggest([FromQuery] Guid partyId, [FromQuery] Guid? openItemId, [FromQuery] Guid? creditOpenItemId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<AllocationSuggestionDto>(new SuggestAllocations(partyId, openItemId ?? creditOpenItemId ?? Guid.Empty), cancellationToken));

    [HttpPost]
    [HasPermission(EnginePermissions.AllocationManage)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AllocationDto>>>> Create([FromBody] CreateAllocations request, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<IReadOnlyList<AllocationDto>>(new CreateAllocations(request.PartyId, request.Items ?? []), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/allocations?partyId={request.PartyId}", created);
    }

    [HttpPost("{id:guid}/reverse")]
    [HasPermission(EnginePermissions.AllocationManage)]
    public async Task<ActionResult<ApiResponse<AllocationDto>>> Reverse(Guid id, [FromBody] ReverseAllocationRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<AllocationDto>(new ReverseAllocation(id, request.Reason ?? string.Empty), cancellationToken));
}
