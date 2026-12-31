using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Operational;
using Nexora.Reporting.Application.Runs;
using Wolverine;

namespace Nexora.Reporting.Api.Controllers;

/// <summary>Body of an operational reconciliation request: the document-date window of check D (both optional, OR-R2).</summary>
public sealed record OperationalRunRequest(DateOnly? From, DateOnly? To);

/// <summary>
/// Operational reconciliation of the active company (OperationalAccountingEvents.md §4.2): Sales, Purchasing and Inventory
/// against the Accounting Engine's journals, stock and metal payable against the GL, open items against control accounts,
/// stock legs and job-work accrual. Company-wide only (OR-R8); Reporting reads only and never repairs (OR-R9).
/// </summary>
[Route("api/v1/reports/operational-reconciliation")]
public sealed class OperationalReconciliationController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>202 with the run id; the run worker executes it. 409 <c>reconciliation.running</c> while one runs (OR-R6).</summary>
    [HttpPost("runs")]
    [HasPermission(ReportingPermissions.ReconciliationRun)]
    public async Task<ActionResult<ApiResponse<RunRequestedDto>>> StartRun([FromBody] OperationalRunRequest? request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status202Accepted, ApiResponse.Ok(
            await bus.InvokeAsync<RunRequestedDto>(new RequestOperationalReconciliation(request?.From, request?.To), cancellationToken),
            StatusCodes.Status202Accepted, "Accepted; the run starts shortly."));

    [HttpGet("runs")]
    [HasPermission(ReportingPermissions.ReconciliationView)]
    public async Task<ActionResult<ApiResponse<PagedResult<OperationalRunDto>>>> RunHistory(
        [FromQuery] string? outcome = null, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<OperationalRunDto>>(new ListOperationalRuns(outcome, pageNumber, pageSize), cancellationToken));

    /// <summary>One run with its counts and paged differences, optionally of one check; another company's run answers 404.</summary>
    [HttpGet("runs/{id:guid}")]
    [HasPermission(ReportingPermissions.ReconciliationView)]
    public async Task<ActionResult<ApiResponse<OperationalRunDetailDto>>> RunDetail(
        Guid id, [FromQuery] string? check = null, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<OperationalRunDetailDto>(new GetOperationalRun(id, check, pageNumber, pageSize), cancellationToken));

    /// <summary>Per check the result of the latest finished run, the latest run, open exceptions and pending events.</summary>
    [HttpGet("status")]
    [HasPermission(ReportingPermissions.ReconciliationView)]
    public async Task<ActionResult<ApiResponse<OperationalStatusDto>>> CurrentStatus(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OperationalStatusDto>(new GetOperationalStatus(), cancellationToken));
}
