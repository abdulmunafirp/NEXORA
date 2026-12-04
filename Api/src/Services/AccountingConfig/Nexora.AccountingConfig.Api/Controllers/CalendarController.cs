using Microsoft.AspNetCore.Mvc;
using Nexora.AccountingConfig.Application;
using Nexora.AccountingConfig.Application.Calendar;
using Nexora.AccountingConfig.Domain.Calendar;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.AccountingConfig.Api.Controllers;

/// <summary>Body of a period action: the row version last read and, for re-open, the reason.</summary>
public sealed record PeriodActionRequest(uint RowVersion, string? Reason);

/// <summary>
/// Financial years and periods of the active company (FinancialPeriods.md §1.4). Each period action has its own endpoint
/// and permission; every change is audited (category Configuration) and published.
/// </summary>
[Route("api/v1/accounts")]
public sealed class CalendarController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("years")]
    [HasPermission(AccountingConfigPermissions.YearView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FinancialYearDto>>>> Years(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<FinancialYearDto>>(new ListFinancialYears(), cancellationToken));

    /// <summary>Creates a year (start on the first day of a month; contiguous with the latest year) with its twelve periods.</summary>
    [HttpPost("years")]
    [HasPermission(AccountingConfigPermissions.YearCreate)]
    public async Task<ActionResult<ApiResponse<FinancialYearDto>>> CreateYear([FromBody] CreateFinancialYear command, CancellationToken cancellationToken)
    {
        var year = await bus.InvokeAsync<FinancialYearDto>(command, cancellationToken);
        return CreatedResponse($"/api/v1/accounts/years/{year.Id}/periods", year);
    }

    /// <summary>The close checklist: each precondition with pass / fail and a message (YearEndClosing.md §1.1).</summary>
    [HttpGet("years/{id:guid}/close-checklist")]
    [HasPermission(AccountingConfigPermissions.YearView)]
    public async Task<ActionResult<ApiResponse<YearCloseChecklistDto>>> CloseChecklist(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<YearCloseChecklistDto>(new GetYearCloseChecklist(id), cancellationToken));

    /// <summary>Starts the close: the year becomes Closing until the Engine has posted the closing journal (409 <c>year.close_precondition</c>).</summary>
    [HttpPost("years/{id:guid}/close")]
    [HasPermission(AccountingConfigPermissions.YearClose)]
    public async Task<ActionResult<ApiResponse<FinancialYearDto>>> CloseYear(Guid id, [FromBody] PeriodActionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<FinancialYearDto>(new CloseFinancialYear(id, request.RowVersion), cancellationToken));

    /// <summary>Re-opens the latest closed year with a reason (10+ characters); the Engine reverses the closing journal.</summary>
    [HttpPost("years/{id:guid}/reopen")]
    [HasPermission(AccountingConfigPermissions.YearReopen)]
    public async Task<ActionResult<ApiResponse<FinancialYearDto>>> ReopenYear(Guid id, [FromBody] PeriodActionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<FinancialYearDto>(new ReopenFinancialYear(id, request.Reason, request.RowVersion), cancellationToken));

    [HttpGet("years/{id:guid}/periods")]
    [HasPermission(AccountingConfigPermissions.YearView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FinancialPeriodDto>>>> Periods(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<FinancialPeriodDto>>(new ListYearPeriods(id), cancellationToken));

    /// <summary>The Open periods of the company (journal form).</summary>
    [HttpGet("periods/current")]
    [HasPermission(AccountingConfigPermissions.YearView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FinancialPeriodDto>>>> Current(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<FinancialPeriodDto>>(new ListOpenPeriods(), cancellationToken));

    /// <summary>The period of a date (journal form shows its name and status); 404 when no year covers the date.</summary>
    [HttpGet("periods/for-date")]
    [HasPermission(AccountingConfigPermissions.YearView)]
    public async Task<ActionResult<ApiResponse<FinancialPeriodDto>>> ForDate([FromQuery] DateOnly date, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<FinancialPeriodDto>(new GetPeriodForDate(date), cancellationToken));

    [HttpGet("periods/{id:guid}/history")]
    [HasPermission(AccountingConfigPermissions.YearView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PeriodStatusChangeDto>>>> History(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PeriodStatusChangeDto>>(new GetPeriodHistory(id), cancellationToken));

    /// <summary>Future → Open, or SoftClosed → Open (undo a soft close).</summary>
    [HttpPost("periods/{id:guid}/open")]
    [HasPermission(AccountingConfigPermissions.PeriodOpen)]
    public Task<ActionResult<ApiResponse<FinancialPeriodDto>>> Open(Guid id, [FromBody] PeriodActionRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, PeriodActions.OpenAction, request, cancellationToken);

    /// <summary>Open → SoftClosed: the Engine accepts no more postings for the period.</summary>
    [HttpPost("periods/{id:guid}/soft-close")]
    [HasPermission(AccountingConfigPermissions.PeriodClose)]
    public Task<ActionResult<ApiResponse<FinancialPeriodDto>>> SoftClose(Guid id, [FromBody] PeriodActionRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, PeriodActions.SoftClose, request, cancellationToken);

    /// <summary>SoftClosed → Closed when earlier periods are closed and no journal of the period is pending.</summary>
    [HttpPost("periods/{id:guid}/close")]
    [HasPermission(AccountingConfigPermissions.PeriodClose)]
    public Task<ActionResult<ApiResponse<FinancialPeriodDto>>> Close(Guid id, [FromBody] PeriodActionRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, PeriodActions.Close, request, cancellationToken);

    /// <summary>Closed → Open with a reason, when no later period is closed.</summary>
    [HttpPost("periods/{id:guid}/reopen")]
    [HasPermission(AccountingConfigPermissions.PeriodReopen)]
    public Task<ActionResult<ApiResponse<FinancialPeriodDto>>> Reopen(Guid id, [FromBody] PeriodActionRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, PeriodActions.Reopen, request, cancellationToken);

    private async Task<ActionResult<ApiResponse<FinancialPeriodDto>>> ChangeAsync(Guid id, string action, PeriodActionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<FinancialPeriodDto>(new ChangePeriodStatus(id, action, request.Reason, request.RowVersion), cancellationToken));
}
