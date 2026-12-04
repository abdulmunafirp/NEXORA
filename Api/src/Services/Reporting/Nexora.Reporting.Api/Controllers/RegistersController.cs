using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Reports;
using Wolverine;

namespace Nexora.Reporting.Api.Controllers;

/// <summary>
/// Register and sub-ledger reports of the active company (RegistersAndSubledgerReports.md, C5 – APIs only). Same report
/// foundation as the statements: permission of the family, company ready (503 with <c>Retry-After</c>, also while a company
/// loaded before C5 waits for its upgrade run – Z3), branch scope (403 for foreign units), one read-only snapshot, 413 above
/// the row cap. The receivable and payable reports have one route per ledger, each with its own permission (Z8, Z10).
/// </summary>
[Route("api/v1/reports")]
[ReportExceptionFilter]
public sealed class RegistersController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Posted journals of the date range in date / number order; status Posted or Reversed (Z13); header-unit scope (Z9).</summary>
    [HttpGet("journal-register")]
    [HasPermission(ReportingPermissions.RegistersView)]
    public async Task<ActionResult<ApiResponse<JournalRegisterDto>>> JournalRegister(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string[]? types, [FromQuery] string[]? sourceModules, [FromQuery] string? numberFrom,
        [FromQuery] string? numberTo, [FromQuery] Guid[]? unitIds, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<JournalRegisterDto>(new GetJournalRegister(from, to, types, sourceModules, numberFrom, numberTo, unitIds, pageNumber, pageSize), cancellationToken));

    /// <summary>Receipt, Payment and Contra vouchers with bank / cash account, instrument, payee and party; totals per account and type.</summary>
    [HttpGet("voucher-register")]
    [HasPermission(ReportingPermissions.RegistersView)]
    public async Task<ActionResult<ApiResponse<VoucherRegisterDto>>> VoucherRegister(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string[]? voucherTypes, [FromQuery] Guid[]? bankAccountIds, [FromQuery] string? mode,
        [FromQuery] Guid? partyId, [FromQuery] Guid[]? unitIds, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<VoucherRegisterDto>(new GetVoucherRegister(from, to, voucherTypes, bankAccountIds, mode, partyId, unitIds, pageNumber, pageSize), cancellationToken));

    /// <summary>Σ debit / credit / lines of the posted rows by account, journal type, source module or period (optionally a second dimension – Z11).</summary>
    [HttpGet("transaction-summary")]
    [HasPermission(ReportingPermissions.RegistersView)]
    public async Task<ActionResult<ApiResponse<TransactionSummaryDto>>> TransactionSummary(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? groupBy, [FromQuery] string? thenBy, [FromQuery] Guid[]? accountIds, [FromQuery] Guid[]? unitIds,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<TransactionSummaryDto>(new GetTransactionSummary(from, to, groupBy, thenBy, accountIds, unitIds), cancellationToken));

    /// <summary>Receivable ageing at a date (default today): buckets from the settings, credits unallocated (Z6), reconciliation per control account (Z7).</summary>
    [HttpGet("receivables/ageing")]
    [HasPermission(ReportingPermissions.ReceivablesView)]
    public Task<ActionResult<ApiResponse<AgeingDto>>> ReceivableAgeing(
        [FromQuery] DateOnly? asOf, [FromQuery] string? basis, [FromQuery] string? groupBy, [FromQuery] Guid[]? partyIds, [FromQuery] string[]? categories, [FromQuery] Guid[]? unitIds,
        [FromQuery] bool includeItems = false, CancellationToken cancellationToken = default) =>
        AgeingAsync(SubledgerLedgers.Receivable, asOf, basis, groupBy, partyIds, categories, unitIds, includeItems, cancellationToken);

    /// <summary>Payable ageing at a date (default today); as the receivable ageing with credit-positive balances.</summary>
    [HttpGet("payables/ageing")]
    [HasPermission(ReportingPermissions.PayablesView)]
    public Task<ActionResult<ApiResponse<AgeingDto>>> PayableAgeing(
        [FromQuery] DateOnly? asOf, [FromQuery] string? basis, [FromQuery] string? groupBy, [FromQuery] Guid[]? partyIds, [FromQuery] string[]? categories, [FromQuery] Guid[]? unitIds,
        [FromQuery] bool includeItems = false, CancellationToken cancellationToken = default) =>
        AgeingAsync(SubledgerLedgers.Payable, asOf, basis, groupBy, partyIds, categories, unitIds, includeItems, cancellationToken);

    /// <summary>Customer statement: opening, transactions with running balance, allocations, closing, open items at the end date.</summary>
    [HttpGet("receivables/party-statement")]
    [HasPermission(ReportingPermissions.ReceivablesView)]
    public Task<ActionResult<ApiResponse<PartyStatementDto>>> ReceivableStatement(
        [FromQuery] Guid partyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid[]? unitIds, CancellationToken cancellationToken = default) =>
        StatementAsync(SubledgerLedgers.Receivable, partyId, from, to, unitIds, cancellationToken);

    /// <summary>Supplier statement (payable ledger, credit-positive balances).</summary>
    [HttpGet("payables/party-statement")]
    [HasPermission(ReportingPermissions.PayablesView)]
    public Task<ActionResult<ApiResponse<PartyStatementDto>>> PayableStatement(
        [FromQuery] Guid partyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid[]? unitIds, CancellationToken cancellationToken = default) =>
        StatementAsync(SubledgerLedgers.Payable, partyId, from, to, unitIds, cancellationToken);

    private async Task<ActionResult<ApiResponse<AgeingDto>>> AgeingAsync(
        string ledger, DateOnly? asOf, string? basis, string? groupBy, Guid[]? partyIds, string[]? categories, Guid[]? unitIds, bool includeItems, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<AgeingDto>(
            new GetAgeing(ledger, asOf, basis, groupBy, partyIds is { Length: > 0 } ? partyIds : null, categories is { Length: > 0 } ? categories : null, unitIds, includeItems),
            cancellationToken));

    private async Task<ActionResult<ApiResponse<PartyStatementDto>>> StatementAsync(
        string ledger, Guid partyId, DateOnly? from, DateOnly? to, Guid[]? unitIds, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PartyStatementDto>(new GetPartyStatement(partyId, from, to, ledger, unitIds), cancellationToken));
}
