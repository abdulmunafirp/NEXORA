using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Ledger;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingEngine.Api.Controllers;

/// <summary>General ledger of the active company (PostingEngine.md §1.5), limited to the caller's branches.</summary>
[Route("api/v1/accounts/ledger")]
public sealed class LedgerController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Opening balance, paged lines with a running balance, range totals and closing balance of one account.</summary>
    [HttpGet]
    [HasPermission(EnginePermissions.LedgerView)]
    public async Task<ActionResult<ApiResponse<LedgerDto>>> Get(
        [FromQuery] Guid accountId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? unitId,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<LedgerDto>(new GetLedger(accountId, from, to, unitId, pageNumber, pageSize), cancellationToken));

    /// <summary>Every line of the same criteria with the running balance, up to <c>Export:MaxRows</c>. Audited.</summary>
    [HttpGet("export")]
    [HasPermission(EnginePermissions.LedgerExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<LedgerLineDto>>>> Export(
        [FromQuery] Guid accountId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? unitId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<LedgerLineDto>>(new ExportLedger(accountId, from, to, unitId), cancellationToken));

    /// <summary>Accounts (inactive included), branches of the data scope and the default range (Open period of today).</summary>
    [HttpGet("form")]
    [HasPermission(EnginePermissions.LedgerView)]
    public async Task<ActionResult<ApiResponse<LedgerFormDto>>> Form(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<LedgerFormDto>(new GetLedgerForm(), cancellationToken));
}

/// <summary>Trial balance of the active company (PostingEngine.md §1.5), limited to the caller's branches.</summary>
[Route("api/v1/accounts/trial-balance")]
public sealed class TrialBalanceController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>As of a date (<c>asOf</c>) or for one period (<c>periodId</c>); <c>level</c> = <c>account</c> or <c>group:{depth}</c>.</summary>
    [HttpGet]
    [HasPermission(EnginePermissions.TrialBalanceView)]
    public async Task<ActionResult<ApiResponse<TrialBalanceDto>>> Get(
        [FromQuery] DateOnly? asOf, [FromQuery] Guid? periodId, [FromQuery] Guid? unitId, [FromQuery] string? level, [FromQuery] bool includeZero, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TrialBalanceDto>(new GetTrialBalance(asOf, periodId, unitId, level, includeZero), cancellationToken));

    /// <summary>The same rows for CSV / PDF. Audited.</summary>
    [HttpGet("export")]
    [HasPermission(EnginePermissions.TrialBalanceExport)]
    public async Task<ActionResult<ApiResponse<ExportResult<TrialBalanceRowDto>>>> Export(
        [FromQuery] DateOnly? asOf, [FromQuery] Guid? periodId, [FromQuery] Guid? unitId, [FromQuery] string? level, [FromQuery] bool includeZero, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<TrialBalanceRowDto>>(new ExportTrialBalance(new GetTrialBalance(asOf, periodId, unitId, level, includeZero)), cancellationToken));

    /// <summary>Recomputes the balances from the GL rows and reports differences (expected: none).</summary>
    [HttpGet("verify")]
    [HasPermission(EnginePermissions.TrialBalanceView)]
    public async Task<ActionResult<ApiResponse<VerifyDto>>> Verify(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<VerifyDto>(new VerifyTrialBalance(), cancellationToken));

    /// <summary>Compares the opening snapshot of <paramref name="yearId"/> with the trial balance as of the day before it starts (YearEndClosing.md §1.3).</summary>
    [HttpGet("opening-check")]
    [HasPermission(EnginePermissions.TrialBalanceView)]
    public async Task<ActionResult<ApiResponse<Application.YearClose.OpeningCheckDto>>> OpeningCheck([FromQuery] Guid yearId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<Application.YearClose.OpeningCheckDto>(new Application.YearClose.GetOpeningCheck(yearId), cancellationToken));

    /// <summary>Periods (three years back, one ahead), branches of the data scope and the deepest group level.</summary>
    [HttpGet("form")]
    [HasPermission(EnginePermissions.TrialBalanceView)]
    public async Task<ActionResult<ApiResponse<TrialBalanceFormDto>>> Form(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TrialBalanceFormDto>(new GetTrialBalanceForm(), cancellationToken));
}
