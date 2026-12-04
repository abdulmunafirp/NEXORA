using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.AccountingEngine.Application.Vouchers;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Controllers;

/// <summary>Body of <c>PUT /vouchers/{id}</c>.</summary>
public sealed record UpdateVoucherRequest(VoucherInput Voucher, uint RowVersion);

/// <summary>Body of <c>PUT /bank-accounts/{id}</c>.</summary>
public sealed record UpdateBankAccountRequest(BankAccountInput Account, uint RowVersion);

/// <summary>Body of bank account deactivate / reactivate.</summary>
public sealed record BankAccountStatusRequest(uint RowVersion);

/// <summary>
/// Receipt, payment and contra vouchers (VoucherManagement.md): typed journals with the Phase 2A lifecycle. The action
/// endpoints check that the id is a voucher and reuse the journal use cases under the voucher permissions.
/// </summary>
[Route("api/v1/accounts/vouchers")]
public sealed class VouchersController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Paged vouchers of one type (<c>voucherType</c> required); filters: status, dates, bank account, party, branch; search.</summary>
    [HttpGet]
    [HasPermission(EnginePermissions.VoucherView)]
    public async Task<ActionResult<ApiResponse<PagedResult<VoucherListItemDto>>>> Search(
        [FromQuery] VoucherCriteria criteria,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<VoucherListItemDto>>(new SearchVouchers(criteria, pageNumber, pageSize), cancellationToken));

    [HttpGet("export")]
    [HasPermission(EnginePermissions.VoucherExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<VoucherListItemDto>>>> Export([FromQuery] VoucherCriteria criteria, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<VoucherListItemDto>>(new ExportVouchers(criteria), cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(EnginePermissions.VoucherView)]
    public async Task<ActionResult<ApiResponse<VoucherDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<VoucherDto>(new GetVoucher(id), cancellationToken));

    /// <summary>Accounts the voucher form offers (active, posting allowed).</summary>
    [HttpGet("form/accounts")]
    [HasPermission(EnginePermissions.VoucherView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PostableAccountDto>>>> FormAccounts(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PostableAccountDto>>(new GetJournalFormAccounts(), cancellationToken));

    [HttpGet("form/branches")]
    [HasPermission(EnginePermissions.VoucherView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<JournalBranchDto>>>> FormBranches(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<JournalBranchDto>>(new GetJournalFormBranches(), cancellationToken));

    [HttpGet("form/parties")]
    [HasPermission(EnginePermissions.VoucherView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PartyOptionDto>>>> FormParties(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PartyOptionDto>>(new GetPartyOptions(), cancellationToken));

    /// <summary>Open items a receipt (customer debits) or payment (supplier credits) may settle, with the auto-suggest setting.</summary>
    [HttpGet("form/open-items")]
    [HasPermission(EnginePermissions.VoucherView)]
    public async Task<ActionResult<ApiResponse<VoucherOpenItemsDto>>> FormOpenItems([FromQuery] Guid partyId, [FromQuery] string voucherType, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<VoucherOpenItemsDto>(new GetVoucherOpenItems(partyId, voucherType), cancellationToken));

    [HttpGet("form/bank-accounts")]
    [HasPermission(EnginePermissions.VoucherView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BankAccountOptionDto>>>> FormBankAccounts(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<BankAccountOptionDto>>(new GetBankAccountOptions(), cancellationToken));

    [HttpGet("form/period")]
    [HasPermission(EnginePermissions.VoucherView)]
    public async Task<ActionResult<ApiResponse<JournalPeriodDto>>> FormPeriod([FromQuery] DateOnly date, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<JournalPeriodDto>(new GetJournalFormPeriod(date), cancellationToken));

    /// <summary>Data for the client-side PDF (P2B-Q14); audited.</summary>
    [HttpGet("{id:guid}/print-data")]
    [HasPermission(EnginePermissions.VoucherPrint)]
    public async Task<ActionResult<ApiResponse<VoucherPrintDto>>> PrintData(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<VoucherPrintDto>(new GetVoucherPrintData(id), cancellationToken));

    [HttpPost]
    [HasPermission(EnginePermissions.VoucherCreate)]
    public async Task<ActionResult<ApiResponse<VoucherDto>>> Create([FromBody] VoucherInput voucher, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<VoucherDto>(new CreateVoucher(voucher), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/vouchers/{created.Journal.Id}", created);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(EnginePermissions.VoucherEdit)]
    public async Task<ActionResult<ApiResponse<VoucherDto>>> Update(Guid id, [FromBody] UpdateVoucherRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<VoucherDto>(new UpdateVoucher(id, request.Voucher, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/submit")]
    [HasPermission(EnginePermissions.VoucherSubmit)]
    public async Task<ActionResult<ApiResponse<SubmitJournalResultDto>>> Submit(Guid id, [FromBody] SubmitJournalRequest request, CancellationToken cancellationToken)
    {
        await bus.InvokeAsync(new EnsureVoucher(id), cancellationToken);
        return OkResponse(await bus.InvokeAsync<SubmitJournalResultDto>(new SubmitJournal(id, request.RowVersion), cancellationToken));
    }

    [HttpPost("{id:guid}/withdraw")]
    [HasPermission(EnginePermissions.VoucherSubmit)]
    public async Task<ActionResult<ApiResponse<VoucherDto>>> Withdraw(Guid id, [FromBody] SubmitJournalRequest request, CancellationToken cancellationToken)
    {
        await bus.InvokeAsync(new EnsureVoucher(id), cancellationToken);
        await bus.InvokeAsync<JournalDto>(new WithdrawJournal(id, request.RowVersion), cancellationToken);
        return OkResponse(await bus.InvokeAsync<VoucherDto>(new GetVoucher(id), cancellationToken));
    }

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(EnginePermissions.VoucherCancel)]
    public async Task<ActionResult<ApiResponse<VoucherDto>>> Cancel(Guid id, [FromBody] CancelJournalRequest request, CancellationToken cancellationToken)
    {
        await bus.InvokeAsync(new EnsureVoucher(id), cancellationToken);
        await bus.InvokeAsync<JournalDto>(new CancelJournal(id, request.Reason, request.RowVersion), cancellationToken);
        return OkResponse(await bus.InvokeAsync<VoucherDto>(new GetVoucher(id), cancellationToken));
    }

    [HttpPost("{id:guid}/copy")]
    [HasPermission(EnginePermissions.VoucherCreate)]
    public async Task<ActionResult<ApiResponse<VoucherDto>>> Copy(Guid id, CancellationToken cancellationToken)
    {
        await bus.InvokeAsync(new EnsureVoucher(id), cancellationToken);
        var copy = await bus.InvokeAsync<JournalDto>(new CopyJournal(id), cancellationToken);
        var voucher = await bus.InvokeAsync<VoucherDto>(new GetVoucher(copy.Id), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/vouchers/{copy.Id}", voucher);
    }

    /// <summary>Posts an approved voucher (number from its type's sequence); <c>Idempotency-Key</c> optional.</summary>
    [HttpPost("{id:guid}/post")]
    [HasPermission(EnginePermissions.VoucherPost)]
    public async Task<ActionResult<ApiResponse<PostingResultDto>>> Post(Guid id, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        await bus.InvokeAsync(new EnsureVoucher(id), cancellationToken);
        return OkResponse(await bus.InvokeAsync<PostingResultDto>(new PostJournal(id, idempotencyKey), cancellationToken));
    }

    [HttpPost("{id:guid}/reverse")]
    [HasPermission(EnginePermissions.VoucherReverse)]
    public async Task<ActionResult<ApiResponse<PostingResultDto>>> Reverse(
        Guid id, [FromBody] ReverseJournalRequest request, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        await bus.InvokeAsync(new EnsureVoucher(id), cancellationToken);
        return OkResponse(await bus.InvokeAsync<PostingResultDto>(new ReverseJournal(id, request.ReversalDate, request.Narration, request.RowVersion, idempotencyKey), cancellationToken));
    }
}

/// <summary>Bank and cash accounts (CashAndBank.md §1.1–§1.2); account numbers masked except <c>GET /{id}/account-number</c>.</summary>
[Route("api/v1/accounts/bank-accounts")]
public sealed class BankAccountsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(EnginePermissions.BankView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BankAccountDto>>>> List([FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<BankAccountDto>>(new ListBankAccounts(includeInactive), cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(EnginePermissions.BankView)]
    public async Task<ActionResult<ApiResponse<BankAccountDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankAccountDto>(new GetBankAccount(id), cancellationToken));

    /// <summary>Bank / Cash control accounts for the bank account form.</summary>
    [HttpGet("form/ledger-accounts")]
    [HasPermission(EnginePermissions.BankView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PostableAccountDto>>>> FormLedgerAccounts(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PostableAccountDto>>(new GetControlAccountOptions(["Bank", "Cash"]), cancellationToken));

    [HttpGet("{id:guid}/account-number")]
    [HasPermission(EnginePermissions.BankConfigure)]
    public async Task<ActionResult<ApiResponse<BankAccountNumberDto>>> AccountNumber(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankAccountNumberDto>(new GetBankAccountNumber(id), cancellationToken));

    [HttpGet("{id:guid}/transactions")]
    [HasPermission(EnginePermissions.BankView)]
    public async Task<ActionResult<ApiResponse<BankTransactionsDto>>> Transactions(Guid id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] bool? cleared, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankTransactionsDto>(new GetBankTransactions(id, from, to, cleared), cancellationToken));

    [HttpPost]
    [HasPermission(EnginePermissions.BankConfigure)]
    public async Task<ActionResult<ApiResponse<BankAccountDto>>> Create([FromBody] BankAccountInput account, CancellationToken cancellationToken)
    {
        var created = await bus.InvokeAsync<BankAccountDto>(new CreateBankAccount(account), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/bank-accounts/{created.Id}", created);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(EnginePermissions.BankConfigure)]
    public async Task<ActionResult<ApiResponse<BankAccountDto>>> Update(Guid id, [FromBody] UpdateBankAccountRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankAccountDto>(new UpdateBankAccount(id, request.Account, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/deactivate")]
    [HasPermission(EnginePermissions.BankConfigure)]
    public async Task<ActionResult<ApiResponse<BankAccountDto>>> Deactivate(Guid id, [FromBody] BankAccountStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankAccountDto>(new SetBankAccountStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/reactivate")]
    [HasPermission(EnginePermissions.BankConfigure)]
    public async Task<ActionResult<ApiResponse<BankAccountDto>>> Reactivate(Guid id, [FromBody] BankAccountStatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankAccountDto>(new SetBankAccountStatus(id, true, request.RowVersion), cancellationToken));
}
