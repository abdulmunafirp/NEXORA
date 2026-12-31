using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Controllers;

/// <summary>Body of <c>PUT /parties/{id}</c>.</summary>
public sealed record UpdatePartyRequest(PartyInput Party, uint RowVersion);

/// <summary>Body of deactivate / reactivate.</summary>
public sealed record PartyStatusRequest(uint RowVersion);

/// <summary>
/// Customers and suppliers of the active company (ReceivablesPayables.md §1.1, §1.5). Changes are audited (MasterData);
/// the tax id is masked everywhere except <c>GET /{id}/tax-id</c> (editors only, audited).
/// </summary>
[Route("api/v1/accounts/parties")]
public sealed class PartiesController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(EnginePermissions.PartyView)]
    public async Task<ActionResult<ApiResponse<PagedResult<PartyListItemDto>>>> Search(
        [FromQuery] PartyCriteria criteria,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<PartyListItemDto>>(new SearchParties(criteria, pageNumber, pageSize), cancellationToken));

    [HttpGet("export")]
    [HasPermission(EnginePermissions.PartyExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<PartyListItemDto>>>> Export([FromQuery] PartyCriteria criteria, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<PartyListItemDto>>(new ExportParties(criteria), cancellationToken));

    /// <summary>Receivable / Payable control accounts for the party form.</summary>
    [HttpGet("form/control-accounts")]
    [HasPermission(EnginePermissions.PartyView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Application.Journals.PostableAccountDto>>>> FormControlAccounts(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<Application.Journals.PostableAccountDto>>(new GetControlAccountOptions(["Receivable", "Payable"]), cancellationToken));

    [HttpGet("address-types")]
    [HasPermission(EnginePermissions.PartyView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AddressTypeDto>>>> AddressTypes(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<AddressTypeDto>>(new ListPartyAddressTypes(), cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(EnginePermissions.PartyView)]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyDto>(new GetParty(id), cancellationToken));

    /// <summary>The full tax id (editors only; audited without the value).</summary>
    [HttpGet("{id:guid}/tax-id")]
    [HasPermission(EnginePermissions.PartyEdit)]
    public async Task<ActionResult<ApiResponse<PartyTaxIdDto>>> TaxId(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyTaxIdDto>(new GetPartyTaxId(id), cancellationToken));

    [HttpPost]
    [HasPermission(EnginePermissions.PartyCreate)]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Create([FromBody] PartyInput party, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<PartyDto>(new CreateParty(party), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/parties/{created.Id}", created);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(EnginePermissions.PartyEdit)]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Update(Guid id, [FromBody] UpdatePartyRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyDto>(new UpdateParty(id, request.Party, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/deactivate")]
    [HasPermission(EnginePermissions.PartyDeactivate)]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Deactivate(Guid id, [FromBody] PartyStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyDto>(new SetPartyStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/reactivate")]
    [HasPermission(EnginePermissions.PartyDeactivate)]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Reactivate(Guid id, [FromBody] PartyStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyDto>(new SetPartyStatus(id, true, request.RowVersion), cancellationToken));

    /// <summary>Opening balance, posted party lines with running balance and closing balance (default: this year to date).</summary>
    [HttpGet("{id:guid}/ledger")]
    [HasPermission(EnginePermissions.PartyView)]
    public async Task<ActionResult<ApiResponse<PartyLedgerDto>>> Ledger(Guid id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? accountId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyLedgerDto>(new GetPartyLedger(id, from, to, accountId), cancellationToken));

    /// <summary>The party's open items, oldest due first; <c>status=open</c> = Open + PartlyAllocated.</summary>
    [HttpGet("{id:guid}/open-items")]
    [HasPermission(EnginePermissions.PartyView)]
    public async Task<ActionResult<ApiResponse<PagedResult<OpenItemDto>>>> OpenItems(
        Guid id, [FromQuery] string? status, [FromQuery] string? side,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<OpenItemDto>>(new SearchOpenItems(id, null, status, side, null, pageNumber, pageSize), cancellationToken));
}

/// <summary>Open items across parties and the sub-ledger check (ReceivablesPayables.md §1.3, §1.5).</summary>
[Route("api/v1/accounts/open-items")]
public sealed class OpenItemsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(EnginePermissions.PartyView)]
    public async Task<ActionResult<ApiResponse<PagedResult<OpenItemDto>>>> Search(
        [FromQuery] Guid? partyId, [FromQuery] Guid? accountId, [FromQuery] string? status, [FromQuery] string? side, [FromQuery] DateOnly? dueBefore,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<OpenItemDto>>(new SearchOpenItems(partyId, accountId, status, side, dueBefore, pageNumber, pageSize), cancellationToken));

    /// <summary>Per control account: GL balance of party lines, Σ open items, lines without party, difference (must be 0).</summary>
    [HttpGet("verify")]
    [HasPermission(EnginePermissions.PartyView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OpenItemVerifyDto>>>> Verify([FromQuery] Guid? accountId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<OpenItemVerifyDto>>(new VerifyOpenItems(accountId), cancellationToken));
}

/// <summary>
/// Development-only hook of the runtime tests (Phase4_C1_Task_Plan.md §5, PM-12 / PM-13; P2B-Q13 harness rule): puts the
/// session's company back in <c>Engine</c> mode. Answers 404 unless <c>Harness:Enabled</c> is true and the environment is
/// Development; not routed through the gateway.
/// </summary>
[Route("api/v1/accounts/parties/test")]
public sealed class PartyMasterHarnessController(IMessageBus bus, IConfiguration configuration, IWebHostEnvironment environment) : ApiControllerBase
{
    [HttpPost("engine-mode")]
    [HasPermission(EnginePermissions.PartyMigrate)]
    public async Task<IActionResult> EngineMode(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Harness:Enabled") || !environment.IsDevelopment())
        {
            return NotFound();
        }

        return Ok(ApiResponse.Ok(await bus.InvokeAsync<PartyMasterModeDto>(new ResetPartyMasterForTests(), cancellationToken)));
    }
}
