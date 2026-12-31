using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Runs;
using Wolverine;

namespace Nexora.Reporting.Api.Controllers;

/// <summary>Body of a rebuild request.</summary>
public sealed record RebuildRequest(string? Reason);

/// <summary>
/// Reporting data status of the active company (ReportingProjections.md §1.4–§1.6, C2 plan §6): load state, freshness,
/// reconciliation and rebuild history; rebuild and reconcile on request. Every endpoint works on the session's active
/// company only (Q3); rebuild and reconcile need the whole company in the caller's data scope (D6).
/// </summary>
[Route("api/v1/reports/projections")]
public sealed class ProjectionsController(IMessageBus bus) : ApiControllerBase
{
    [HttpGet("status")]
    [HasPermission(ReportingPermissions.ProjectionView)]
    public async Task<ActionResult<ApiResponse<ProjectionStatusDto>>> Status(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ProjectionStatusDto>(new GetProjectionStatus(), cancellationToken));

    /// <summary>202 with the run id; the run worker executes it (shadow copy, then swap). 409 while a rebuild or load runs.</summary>
    [HttpPost("rebuild")]
    [HasPermission(ReportingPermissions.ProjectionRebuild)]
    public async Task<ActionResult<ApiResponse<RunRequestedDto>>> Rebuild([FromBody] RebuildRequest request, CancellationToken cancellationToken) =>
        AcceptedResponse(await bus.InvokeAsync<RunRequestedDto>(new RequestRebuild(request.Reason ?? string.Empty), cancellationToken));

    /// <summary>
    /// C12a: 202 with the run id; the run worker re-reads the operational feeds and removes rows the owners no longer hold (mark and sweep).
    /// 409 while an operational load or rebuild runs, 503 while the operational data is not loaded yet.
    /// </summary>
    [HttpPost("operational-rebuild")]
    [HasPermission(ReportingPermissions.ProjectionRebuild)]
    public async Task<ActionResult<ApiResponse<RunRequestedDto>>> OperationalRebuild([FromBody] RebuildRequest request, CancellationToken cancellationToken) =>
        AcceptedResponse(await bus.InvokeAsync<RunRequestedDto>(new Application.OperationalData.RequestOperationalRebuild(request.Reason ?? string.Empty), cancellationToken));

    [HttpGet("rebuild-runs")]
    [HasPermission(ReportingPermissions.ProjectionView)]
    public async Task<ActionResult<ApiResponse<PagedResult<RebuildRunDto>>>> RebuildRuns(
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<RebuildRunDto>>(new ListRebuildRuns(pageNumber, pageSize), cancellationToken));

    /// <summary>
    /// Development-only test seam (R-C4-a): holds a manual rebuild of the active company in its pause before the swap until
    /// <c>test-release</c>. 404 unless <c>Reporting:Testing:RebuildPauseSeconds</c> is set (refused outside Development).
    /// </summary>
    [HttpPost("rebuild-runs/{id:guid}/test-hold")]
    [HasPermission(ReportingPermissions.ProjectionRebuild)]
    public async Task<ActionResult<ApiResponse<RebuildTestHoldDto>>> HoldRebuild(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RebuildTestHoldDto>(new HoldRebuildRun(id, true), cancellationToken));

    /// <summary>Development-only test seam: ends the hold; the run swaps.</summary>
    [HttpPost("rebuild-runs/{id:guid}/test-release")]
    [HasPermission(ReportingPermissions.ProjectionRebuild)]
    public async Task<ActionResult<ApiResponse<RebuildTestHoldDto>>> ReleaseRebuild(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RebuildTestHoldDto>(new HoldRebuildRun(id, false), cancellationToken));

    /// <summary>202 with the run id; 409 while a reconciliation of the company runs.</summary>
    [HttpPost("reconcile")]
    [HasPermission(ReportingPermissions.ProjectionRebuild)]
    public async Task<ActionResult<ApiResponse<RunRequestedDto>>> Reconcile(CancellationToken cancellationToken) =>
        AcceptedResponse(await bus.InvokeAsync<RunRequestedDto>(new RequestReconciliation(), cancellationToken));

    [HttpGet("reconciliation-runs")]
    [HasPermission(ReportingPermissions.ProjectionView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ReconciliationRunDto>>>> ReconciliationRuns(
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<ReconciliationRunDto>>(new ListReconciliationRuns(pageNumber, pageSize), cancellationToken));

    /// <summary>202 Accepted: the run is queued for the run worker (the envelope carries the run id).</summary>
    private ActionResult<ApiResponse<T>> AcceptedResponse<T>(T data) =>
        StatusCode(StatusCodes.Status202Accepted, ApiResponse.Ok(data, StatusCodes.Status202Accepted, "Accepted; the run starts shortly."));

    /// <summary>One run with its differences (paged, names from the projection); another company's run answers 404.</summary>
    [HttpGet("reconciliation-runs/{id:guid}")]
    [HasPermission(ReportingPermissions.ProjectionView)]
    public async Task<ActionResult<ApiResponse<ReconciliationRunDetailDto>>> ReconciliationRun(
        Guid id, [FromQuery] int pageNumber = PagingLimits.MinPageNumber, [FromQuery] int pageSize = PagingLimits.DefaultPageSize, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<ReconciliationRunDetailDto>(new GetReconciliationRun(id, pageNumber, pageSize), cancellationToken));
}
