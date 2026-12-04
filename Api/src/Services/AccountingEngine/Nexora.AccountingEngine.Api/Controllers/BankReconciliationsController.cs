using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Domain.Banking;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Controllers;

/// <summary>Body of <c>POST /bank-reconciliations</c>.</summary>
public sealed record StartReconciliationRequest(Guid BankAccountId, DateOnly StatementDate, decimal StatementBalance);

/// <summary>Body of <c>PUT /bank-reconciliations/{id}/items</c>: replaces the selection while Draft.</summary>
public sealed record ReconciliationItemsRequest(IReadOnlyList<ClearedRowInput>? Cleared, IReadOnlyList<StatementLineInput>? StatementLines, decimal StatementBalance, uint RowVersion);

/// <summary>Body of complete / cancel.</summary>
public sealed record ReconciliationVersionRequest(uint RowVersion);

/// <summary>Body of <c>POST /bank-reconciliations/{id}/reopen</c>.</summary>
public sealed record ReopenReconciliationRequest(string Reason, uint RowVersion);

/// <summary>
/// Bank reconciliation (CashAndBank.md §1.3, P2B-Q15): tick the GL rows that appear on the statement; completes when book
/// balance − uncleared = statement balance. Needs company-level data scope (rows of every branch).
/// </summary>
[Route("api/v1/accounts/bank-reconciliations")]
public sealed class BankReconciliationsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet]
    [HasPermission(EnginePermissions.BankReconcile)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BankReconciliationSummaryDto>>>> List([FromQuery] Guid bankAccountId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<BankReconciliationSummaryDto>>(new ListBankReconciliations(bankAccountId), cancellationToken));

    /// <summary>Bank / cash accounts to reconcile (under the reconcile permission, so the screen does not need <c>accounts.bank.view</c>).</summary>
    [HttpGet("form/bank-accounts")]
    [HasPermission(EnginePermissions.BankReconcile)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BankAccountDto>>>> FormBankAccounts(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<BankAccountDto>>(new ListBankAccounts(true), cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(EnginePermissions.BankReconcile)]
    public async Task<ActionResult<ApiResponse<BankReconciliationDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankReconciliationDto>(new GetBankReconciliation(id), cancellationToken));

    [HttpPost]
    [HasPermission(EnginePermissions.BankReconcile)]
    public async Task<ActionResult<ApiResponse<BankReconciliationDto>>> Start([FromBody] StartReconciliationRequest request, CancellationToken cancellationToken)
    {
        var started = await bus.InvokeAsync<BankReconciliationDto>(new StartBankReconciliation(request.BankAccountId, request.StatementDate, request.StatementBalance), cancellationToken);
        return CreatedResponse($"/api/v1/accounts/bank-reconciliations/{started.Reconciliation.Id}", started);
    }

    [HttpPut("{id:guid}/items")]
    [HasPermission(EnginePermissions.BankReconcile)]
    public async Task<ActionResult<ApiResponse<BankReconciliationDto>>> Items(Guid id, [FromBody] ReconciliationItemsRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankReconciliationDto>(
            new UpdateBankReconciliationItems(id, request.Cleared ?? [], request.StatementLines ?? [], request.StatementBalance, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/complete")]
    [HasPermission(EnginePermissions.BankReconcile)]
    public async Task<ActionResult<ApiResponse<BankReconciliationDto>>> Complete(Guid id, [FromBody] ReconciliationVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankReconciliationDto>(new CompleteBankReconciliation(id, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(EnginePermissions.BankReconcile)]
    public async Task<ActionResult<ApiResponse<BankReconciliationSummaryDto>>> Cancel(Guid id, [FromBody] ReconciliationVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankReconciliationSummaryDto>(new CancelBankReconciliation(id, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/reopen")]
    [HasPermission(EnginePermissions.BankReconcile)]
    public async Task<ActionResult<ApiResponse<BankReconciliationDto>>> Reopen(Guid id, [FromBody] ReopenReconciliationRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<BankReconciliationDto>(new ReopenBankReconciliation(id, request.Reason ?? string.Empty, request.RowVersion), cancellationToken));
}
