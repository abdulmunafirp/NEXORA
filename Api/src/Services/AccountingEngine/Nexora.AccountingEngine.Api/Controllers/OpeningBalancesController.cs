using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Opening;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Controllers;

/// <summary>Body of <c>POST /opening-balances/finalise</c>.</summary>
public sealed record FinaliseOpeningRequest(uint RowVersion);

/// <summary>
/// Opening balances (OpeningBalances.md §1.2): one opening journal per company dated on the first day of the first
/// financial year; finalise adds the difference on the flagged account and submits it (transaction type
/// <c>accounts.opening</c>). Posting and reversal use the journal endpoints.
/// </summary>
[Route("api/v1/accounts/opening-balances")]
public sealed class OpeningBalancesController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(EnginePermissions.OpeningView)]
    public async Task<ActionResult<ApiResponse<OpeningBalancesDto>>> Get(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OpeningBalancesDto>(new GetOpeningBalances(), cancellationToken));

    [HttpPut]
    [HasPermission(EnginePermissions.OpeningEdit)]
    public async Task<ActionResult<ApiResponse<OpeningBalancesDto>>> Save([FromBody] OpeningInput opening, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OpeningBalancesDto>(new SaveOpeningBalances(opening with { Lines = opening.Lines ?? [] }), cancellationToken));

    /// <summary>Adds the difference line and submits for approval; answers the submit result (warnings included).</summary>
    [HttpPost("finalise")]
    [HasPermission(EnginePermissions.OpeningFinalise)]
    public async Task<ActionResult<ApiResponse<SubmitJournalResultDto>>> Finalise([FromBody] FinaliseOpeningRequest request, CancellationToken cancellationToken)
    {
        var draft = await bus.InvokeAsync<JournalDto>(new FinaliseOpeningBalances(request.RowVersion), cancellationToken);
        return OkResponse(await bus.InvokeAsync<SubmitJournalResultDto>(new SubmitJournal(draft.Id, draft.RowVersion), cancellationToken));
    }

    /// <summary>Balance-sheet accounts that allow postings (Asset, Liability, Equity) for the opening grid.</summary>
    [HttpGet("form/accounts")]
    [HasPermission(EnginePermissions.OpeningView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PostableAccountDto>>>> FormAccounts(CancellationToken cancellationToken) =>
        OkResponse((await bus.InvokeAsync<IReadOnlyList<PostableAccountDto>>(new GetJournalFormAccounts(), cancellationToken))
            .Where(a => a.AccountTypeCode is "ASSET" or "LIABILITY" or "EQUITY").ToList() as IReadOnlyList<PostableAccountDto>);

    [HttpGet("form/branches")]
    [HasPermission(EnginePermissions.OpeningView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<JournalBranchDto>>>> FormBranches(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<JournalBranchDto>>(new GetJournalFormBranches(), cancellationToken));

    [HttpGet("form/parties")]
    [HasPermission(EnginePermissions.OpeningView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PartyOptionDto>>>> FormParties(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PartyOptionDto>>(new GetPartyOptions(), cancellationToken));
}
