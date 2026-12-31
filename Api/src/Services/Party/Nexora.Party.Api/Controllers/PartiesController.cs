using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Party.Application;
using Nexora.Party.Application.Kyc;
using Nexora.Party.Application.Migration;
using Nexora.Party.Application.Parties;
using Wolverine;

namespace Nexora.Party.Api.Controllers;

/// <summary>Body of <c>PUT /parties/{id}</c>.</summary>
public sealed record UpdatePartyRequest(PartyInput Party, uint RowVersion);

/// <summary>Body of deactivate / reactivate.</summary>
public sealed record PartyStatusRequest(uint RowVersion);

/// <summary>Body of <c>POST /parties/walk-in</c>: optional branch (null = company-wide) and the receivable account.</summary>
public sealed record CreateWalkInRequest(Guid? UnitId, Guid ReceivableAccountId);

/// <summary>Body of <c>POST /parties/{id}/kyc</c>.</summary>
public sealed record AddKycRequest(Guid KycTypeId, string Number, Guid? DocumentId);

/// <summary>
/// Customers, suppliers and karigars of the active company (PartyMaster.md §1.1–§1.7). The permission depends on the party's
/// type (customer / supplier keys; both for <c>Both</c>), so most checks run in the use cases (audited 403 as for
/// <c>[HasPermission]</c>). Tax ids are masked everywhere except the audited reveal endpoints.
/// </summary>
[Route("api/v1/parties")]
public sealed class PartiesController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>List; <c>type</c> = Customer (customers and both) or Supplier (suppliers and both).</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<PartyListItemDto>>>> Search(
        [FromQuery] PartyCriteria criteria,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<PartyListItemDto>>(new SearchParties(criteria, pageNumber, pageSize), cancellationToken));

    [HttpGet("export")]
    public async Task<ActionResult<ApiResponse<ExportResult<PartyListItemDto>>>> Export([FromQuery] PartyCriteria criteria, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<PartyListItemDto>>(new ExportParties(criteria), cancellationToken));

    /// <summary>Control accounts, address types, KYC types, tax regions and the code mode for the party form.</summary>
    [HttpGet("form-options")]
    public async Task<ActionResult<ApiResponse<PartyFormOptionsDto>>> FormOptions(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyFormOptionsDto>(new GetPartyFormOptions(), cancellationToken));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyDto>(new GetParty(id), cancellationToken));

    /// <summary>Full GSTIN, PAN and other tax id (<c>parties.taxid.reveal</c>; audited without the values).</summary>
    [HttpGet("{id:guid}/tax-details")]
    public async Task<ActionResult<ApiResponse<PartyTaxDetailsDto>>> TaxDetails(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyTaxDetailsDto>(new GetPartyTaxDetails(id), cancellationToken));

    /// <summary>Whether the party is used (code / type lock); asks the Accounting Engine.</summary>
    [HttpGet("{id:guid}/usage")]
    public async Task<ActionResult<ApiResponse<PartyUsageDto>>> Usage(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyUsageDto>(new GetPartyUsage(id), cancellationToken));

    [HttpPost]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Create([FromBody] PartyInput party, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<PartyDto>(new CreateParty(party), cancellationToken);
        return CreatedResponse($"/api/v1/parties/{created.Id}", created);
    }

    [HttpPost("walk-in")]
    public async Task<ActionResult<ApiResponse<PartyDto>>> CreateWalkIn([FromBody] CreateWalkInRequest request, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<PartyDto>(new CreateWalkInParty(request.UnitId, request.ReceivableAccountId), cancellationToken);
        return CreatedResponse($"/api/v1/parties/{created.Id}", created);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Update(Guid id, [FromBody] UpdatePartyRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyDto>(new UpdateParty(id, request.Party, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/deactivate")]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Deactivate(Guid id, [FromBody] PartyStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyDto>(new SetPartyStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/reactivate")]
    public async Task<ActionResult<ApiResponse<PartyDto>>> Reactivate(Guid id, [FromBody] PartyStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyDto>(new SetPartyStatus(id, true, request.RowVersion), cancellationToken));

    [HttpGet("{id:guid}/kyc")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PartyKycDto>>>> ListKyc(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PartyKycDto>>(new ListPartyKyc(id), cancellationToken));

    [HttpGet("{id:guid}/kyc/status")]
    public async Task<ActionResult<ApiResponse<PartyKycStatusDto>>> KycStatus(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyKycStatusDto>(new GetPartyKycStatus(id), cancellationToken));

    [HttpPost("{id:guid}/kyc")]
    public async Task<ActionResult<ApiResponse<PartyKycDto>>> AddKyc(Guid id, [FromBody] AddKycRequest request, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<PartyKycDto>(new AddPartyKyc(id, request.KycTypeId, request.Number, request.DocumentId), cancellationToken);
        return CreatedResponse($"/api/v1/parties/{id}/kyc/{created.Id}", created);
    }

    [HttpPost("{id:guid}/kyc/{kycId:guid}/verify")]
    public async Task<ActionResult<ApiResponse<PartyKycDto>>> VerifyKyc(Guid id, Guid kycId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyKycDto>(new VerifyPartyKyc(id, kycId), cancellationToken));

    /// <summary>The stored KYC number (<c>parties.kyc.edit</c>; audited without the value).</summary>
    [HttpGet("{id:guid}/kyc/{kycId:guid}/number")]
    public async Task<ActionResult<ApiResponse<PartyKycNumberDto>>> KycNumber(Guid id, Guid kycId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyKycNumberDto>(new RevealPartyKycNumber(id, kycId), cancellationToken));
}

/// <summary>Body of <c>POST /parties/migration/run</c>: one company, or every company still held by the Engine.</summary>
public sealed record RunMigrationRequest(Guid? OrganizationId);

/// <summary>Migration of the Phase 2B parties from the Accounting Engine (PartyMaster.md §1.8, Phase4_C1_Task_Plan.md §2.3).</summary>
[Route("api/v1/parties/migration")]
public sealed class PartyMigrationController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("status")]
    [HasPermission(PartyPermissions.MigrationRun)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PartyMigrationDto>>>> Status(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PartyMigrationDto>>(new GetPartyMigrationStatus(), cancellationToken));

    [HttpPost("run")]
    [HasPermission(PartyPermissions.MigrationRun)]
    public async Task<ActionResult<ApiResponse<PartyMigrationRunResultDto>>> Run([FromBody] RunMigrationRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyMigrationRunResultDto>(new RunPartyMigration(request.OrganizationId), cancellationToken));

    /// <summary>Whether the session's company is owned by the Party service (any signed-in user; the Masters screens ask it).</summary>
    [HttpGet("mode")]
    public async Task<ActionResult<ApiResponse<PartyMasterModeDto>>> Mode(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyMasterModeDto>(new GetPartyMasterMode(), cancellationToken));
}

/// <summary>
/// Development-only hook of the runtime tests (PM-12 / PM-13): after the Engine took the company's party master back, this
/// service stops owning it until the migration runs again. Answers 404 unless <c>Harness:Enabled</c> is true and the environment
/// is Development; not routed through the gateway.
/// </summary>
[Route("api/v1/parties/test")]
public sealed class PartyMasterHarnessController(IMessageBus bus, IConfiguration configuration, IWebHostEnvironment environment) : ApiControllerBase
{
    [HttpPost("engine-mode")]
    [HasPermission(PartyPermissions.MigrationRun)]
    public async Task<IActionResult> EngineMode(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Harness:Enabled") || !environment.IsDevelopment())
        {
            return NotFound();
        }

        return Ok(ApiResponse.Ok(await bus.InvokeAsync<PartyMasterModeDto>(new ReopenPartyMigrationForTests(), cancellationToken)));
    }
}
