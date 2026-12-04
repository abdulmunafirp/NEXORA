using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Reporting.Application.Reports;
using Wolverine;

namespace Nexora.Reporting.Api.Controllers;

/// <summary>Body of an export / print request of the report viewer.</summary>
public sealed record ReportExportRequest(string? Format, Dictionary<string, string?>? Parameters, int RowCount, Guid[]? UnitIds);

/// <summary>
/// C6 (Phase3_C6_Task_Plan.md §3.1): the report viewer asks here before it produces a CSV / PDF file or the print view.
/// The family's export / print permission is checked inside the use case (one endpoint for every report – W8); an allowed
/// export is audited. 403 stops the export; 400 when the row count is above the limits; 404 for an unknown report.
/// </summary>
[Route("api/v1/reports")]
[Authorize]
public sealed class ReportExportController(IMessageBus bus) : ApiControllerBase
{
    [HttpPost("{report}/export-log")]
    public async Task<ActionResult<ApiResponse<ReportExportDto>>> ExportLog(string report, [FromBody] ReportExportRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReportExportDto>(
            new LogReportExport(report, request.Format, request.Parameters, request.RowCount, request.UnitIds is { Length: > 0 } ? request.UnitIds : null), cancellationToken));

    /// <summary>
    /// Parameter lists of a report screen (A-C6-1): branches of the caller's scope, years, periods, accounts, groups and
    /// classifications from Reporting's reference data. The screen's view permission is checked inside the use case.
    /// </summary>
    [HttpGet("form")]
    public async Task<ActionResult<ApiResponse<ReportFormDto>>> Form([FromQuery] string? report, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ReportFormDto>(new GetReportForm(report ?? string.Empty), cancellationToken));

    /// <summary>Customers / suppliers for a party filter (name or code search, at most 50).</summary>
    [HttpGet("form/parties")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReportFormPartyDto>>>> Parties(
        [FromQuery] string? report, [FromQuery] string? partyType, [FromQuery] string? search, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<ReportFormPartyDto>>(new SearchReportParties(report ?? string.Empty, partyType, search), cancellationToken));
}
