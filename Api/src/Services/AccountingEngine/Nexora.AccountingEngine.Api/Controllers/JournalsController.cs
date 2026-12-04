using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Controllers;

/// <summary>Body of <c>PUT /journals/{id}</c>.</summary>
public sealed record UpdateJournalRequest(JournalInput Journal, uint RowVersion);

/// <summary>Body of submit.</summary>
public sealed record SubmitJournalRequest(uint RowVersion);

/// <summary>Body of reverse: date (default from <c>accounts.reversal.default-date</c>) and narration (default "Reversal of {number}").</summary>
public sealed record ReverseJournalRequest(DateOnly? ReversalDate, string? Narration, uint RowVersion);

/// <summary>Body of cancel (reason required for an approved journal).</summary>
public sealed record CancelJournalRequest(string? Reason, uint RowVersion);

/// <summary>
/// Journals of the active company (JournalManagement.md §1.5), limited to the caller's data scope. Every action is audited
/// (category Transaction).
/// </summary>
[Route("api/v1/accounts/journals")]
public sealed class JournalsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Paged journals; filters: status (also <c>pending</c>), period, date range, branch, journal type; search on numbers and narration.</summary>
    [HttpGet]
    [HasPermission(EnginePermissions.JournalView)]
    public async Task<ActionResult<ApiResponse<PagedResult<JournalListItemDto>>>> Search(
        [FromQuery] JournalCriteria criteria,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<JournalListItemDto>>(new SearchJournals(criteria, pageNumber, pageSize), cancellationToken));

    /// <summary>Every journal matching the list's filters and order, up to <c>Export:MaxRows</c>. Audited.</summary>
    [HttpGet("export")]
    [HasPermission(EnginePermissions.JournalExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<JournalListItemDto>>>> Export([FromQuery] JournalCriteria criteria, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<JournalListItemDto>>(new ExportJournals(criteria), cancellationToken));

    /// <summary>Accounts the journal form offers: active, posting allowed, with type and control kind.</summary>
    [HttpGet("form/accounts")]
    [HasPermission(EnginePermissions.JournalView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PostableAccountDto>>>> FormAccounts(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PostableAccountDto>>(new GetJournalFormAccounts(), cancellationToken));

    /// <summary>Branches the caller may use (data scope), the company itself first.</summary>
    [HttpGet("form/branches")]
    [HasPermission(EnginePermissions.JournalView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<JournalBranchDto>>>> FormBranches(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<JournalBranchDto>>(new GetJournalFormBranches(), cancellationToken));

    /// <summary>Active customers and suppliers for lines on receivable / payable control accounts.</summary>
    [HttpGet("form/parties")]
    [HasPermission(EnginePermissions.JournalView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Application.Parties.PartyOptionDto>>>> FormParties(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<Application.Parties.PartyOptionDto>>(new Application.Parties.GetPartyOptions(), cancellationToken));

    /// <summary>The period of a date with its status (the form shows it next to the date).</summary>
    [HttpGet("form/period")]
    [HasPermission(EnginePermissions.JournalView)]
    public async Task<ActionResult<ApiResponse<JournalPeriodDto>>> FormPeriod([FromQuery] DateOnly date, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JournalPeriodDto>(new GetJournalFormPeriod(date), cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(EnginePermissions.JournalView)]
    public async Task<ActionResult<ApiResponse<JournalDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JournalDto>(new GetJournal(id), cancellationToken));

    /// <summary>Saves a new draft (may be unbalanced; no account or period checks until submit).</summary>
    [HttpPost]
    [HasPermission(EnginePermissions.JournalCreate)]
    public async Task<ActionResult<ApiResponse<JournalDto>>> Create([FromBody] JournalInput journal, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<JournalDto>(new CreateJournal(journal), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/journals/{created.Id}", created);
    }

    /// <summary>Replaces date, branch, narration and lines of a draft.</summary>
    [HttpPut("{id:guid}")]
    [HasPermission(EnginePermissions.JournalEdit)]
    public async Task<ActionResult<ApiResponse<JournalDto>>> Update(Guid id, [FromBody] UpdateJournalRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JournalDto>(new UpdateJournal(id, request.Journal, request.RowVersion), cancellationToken));

    /// <summary>Checks the draft (lines, balance, accounts, Open period) and hands it to approval.</summary>
    [HttpPost("{id:guid}/submit")]
    [HasPermission(EnginePermissions.JournalSubmit)]
    public async Task<ActionResult<ApiResponse<SubmitJournalResultDto>>> Submit(Guid id, [FromBody] SubmitJournalRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<SubmitJournalResultDto>(new SubmitJournal(id, request.RowVersion), cancellationToken));

    /// <summary>Withdraws the caller's own submission from approval (Submitted / Under approval → Draft).</summary>
    [HttpPost("{id:guid}/withdraw")]
    [HasPermission(EnginePermissions.JournalSubmit)]
    public async Task<ActionResult<ApiResponse<JournalDto>>> Withdraw(Guid id, [FromBody] SubmitJournalRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JournalDto>(new WithdrawJournal(id, request.RowVersion), cancellationToken));

    /// <summary>Posts an approved journal: gapless number, GL rows and balances in one transaction. Idempotent (stored result).</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(EnginePermissions.JournalPost)]
    public async Task<ActionResult<ApiResponse<PostingResultDto>>> Post(Guid id, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PostingResultDto>(new PostJournal(id, idempotencyKey), cancellationToken));

    /// <summary>Reverses a posted journal with a posted reversal journal (swapped amounts). Idempotent (stored result).</summary>
    [HttpPost("{id:guid}/reverse")]
    [HasPermission(EnginePermissions.JournalReverse)]
    public async Task<ActionResult<ApiResponse<PostingResultDto>>> Reverse(
        Guid id, [FromBody] ReverseJournalRequest request, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PostingResultDto>(new ReverseJournal(id, request.ReversalDate, request.Narration, request.RowVersion, idempotencyKey), cancellationToken));

    /// <summary>Defaults of the reverse dialog: date from the company setting, its period and status, the narration.</summary>
    [HttpGet("{id:guid}/reversal-defaults")]
    [HasPermission(EnginePermissions.JournalReverse)]
    public async Task<ActionResult<ApiResponse<ReversalDefaultsDto>>> ReversalDefaults(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReversalDefaultsDto>(new GetReversalDefaults(id), cancellationToken));

    /// <summary>General ledger rows of a posted journal, in line order.</summary>
    [HttpGet("{id:guid}/gl-entries")]
    [HasPermission(EnginePermissions.JournalView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<GlEntryDto>>>> GlEntries(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<GlEntryDto>>(new GetJournalGlEntries(id), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(EnginePermissions.JournalCancel)]
    public async Task<ActionResult<ApiResponse<JournalDto>>> Cancel(Guid id, [FromBody] CancelJournalRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JournalDto>(new CancelJournal(id, request.Reason, request.RowVersion), cancellationToken));

    /// <summary>A new draft with the same branch, narration and lines, dated today.</summary>
    [HttpPost("{id:guid}/copy")]
    [HasPermission(EnginePermissions.JournalCreate)]
    public async Task<ActionResult<ApiResponse<JournalDto>>> Copy(Guid id, CancellationToken cancellationToken)
    {
        var copy = await bus.InvokeAsync<JournalDto>(new CopyJournal(id), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/journals/{copy.Id}", copy);
    }
}
