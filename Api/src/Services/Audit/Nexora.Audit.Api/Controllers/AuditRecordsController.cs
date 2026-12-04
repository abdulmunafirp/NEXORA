using Microsoft.AspNetCore.Mvc;
using Nexora.Audit.Application;
using Nexora.Audit.Application.AuditRecords;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Wolverine;

namespace Nexora.Audit.Api.Controllers;

/// <summary>
/// Read-only access to the audit trail (AuditTrail.md §1.3). There is deliberately no create, update or delete
/// endpoint: records arrive only as <c>AuditRecordedV1</c> events.
/// </summary>
[Route("api/v1/audit")]
public sealed class AuditRecordsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>
    /// Searches audit records (newest first by default): mandatory range (<c>from</c>/<c>to</c>, at most 93 days), exact
    /// filters, table search (<c>search</c>) and order (<c>sortBy</c>, <c>sortDirection</c>). The search itself is audited.
    /// </summary>
    /// <param name="criteria">Filters and order (see <see cref="AuditRecordCriteria"/>).</param>
    /// <param name="pageNumber">Page number, starting at 1.</param>
    /// <param name="pageSize">Records per page (1–100).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">A page of audit records.</response>
    [HttpGet("records")]
    [HasPermission(AuditPermissions.ViewRecords)]
    [ProducesResponseType<ApiResponse<PagedResult<AuditRecordSummaryDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<AuditRecordSummaryDto>>>> Search(
        [FromQuery] AuditRecordCriteria criteria,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<AuditRecordSummaryDto>>(new SearchAuditRecords(criteria, pageNumber, pageSize), cancellationToken));

    /// <summary>
    /// All visible records matching the same criteria as the search, up to <c>Export:MaxRows</c> (the result says when
    /// it was cut off). The export is audited.
    /// </summary>
    /// <param name="criteria">Filters and order (see <see cref="AuditRecordCriteria"/>).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("records/export")]
    [HasPermission(AuditPermissions.ExportRecords)]
    [ProducesResponseType<ApiResponse<ExportResult<AuditRecordSummaryDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<ExportResult<AuditRecordSummaryDto>>>> Export(
        [FromQuery] AuditRecordCriteria criteria,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<ExportResult<AuditRecordSummaryDto>>(new ExportAuditRecords(criteria), cancellationToken));

    /// <summary>Gets one audit record with its previous/new values. Viewing is audited.</summary>
    /// <param name="id">Record id (the source event id).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">The audit record.</response>
    /// <response code="404">No record with this id exists.</response>
    [HttpGet("records/{id:guid}")]
    [HasPermission(AuditPermissions.ViewRecords)]
    [ProducesResponseType<ApiResponse<AuditRecordDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<AuditRecordDto>>> Get(Guid id, CancellationToken cancellationToken)
    {
        var record = await bus.InvokeAsync<AuditRecordDto>(new GetAuditRecord(id), cancellationToken);
        return OkResponse(record);
    }

    /// <summary>Recomputes the hash chain for records that occurred in the range and reports the first broken record.</summary>
    /// <remarks>
    /// Sample request:
    ///
    ///     POST /api/v1/audit/integrity-check
    ///     { "from": "2026-11-01T00:00:00Z", "to": "2026-12-01T00:00:00Z" }
    ///
    /// </remarks>
    /// <param name="command">Range to verify (at most 366 days).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">Check result: <c>Valid</c>, <c>Broken</c> (with the first broken sequence number) or <c>Empty</c>.</response>
    [HttpPost("integrity-check")]
    [HasPermission(AuditPermissions.VerifyIntegrity)]
    [ProducesResponseType<ApiResponse<IntegrityCheckResult>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IntegrityCheckResult>>> VerifyIntegrity(
        [FromBody] VerifyAuditIntegrity command,
        CancellationToken cancellationToken)
    {
        var result = await bus.InvokeAsync<IntegrityCheckResult>(command, cancellationToken);
        return OkResponse(result);
    }
}
