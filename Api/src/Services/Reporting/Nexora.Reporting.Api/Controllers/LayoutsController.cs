using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Layouts;
using Wolverine;

namespace Nexora.Reporting.Api.Controllers;

/// <summary>Body of a layout edit: the complete line tree and the row version read.</summary>
public sealed record UpdateLayoutRequest(IReadOnlyList<LayoutLineInput>? Lines, uint RowVersion);

/// <summary>
/// Statement layouts of the active company (FinancialReports.md §1.1; C3 – CRUD, reset and validation, D5). Reading needs
/// <c>reports.layout.view</c>; customise / edit / reset need <c>reports.layout.configure</c> and the whole company in the data
/// scope (X5). Standard layouts are read-only; they are installed after their approval (G2). Changes are audited (category Report).
/// </summary>
[Route("api/v1/reports/layouts")]
public sealed class LayoutsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>The effective layout of <paramref name="kind"/> (BS / PL): the company copy, or the standard of the company's setting.</summary>
    [HttpGet]
    [HasPermission(ReportingPermissions.LayoutView)]
    public async Task<ActionResult<ApiResponse<StatementLayoutDto>>> Effective([FromQuery] string? kind, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StatementLayoutDto>(new GetEffectiveLayout(kind ?? string.Empty), cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(ReportingPermissions.LayoutView)]
    public async Task<ActionResult<ApiResponse<StatementLayoutDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StatementLayoutDto>(new GetLayout(id), cancellationToken));

    /// <summary>The validation result (200 also when the layout has errors).</summary>
    [HttpPost("{id:guid}/validate")]
    [HasPermission(ReportingPermissions.LayoutView)]
    public async Task<ActionResult<ApiResponse<LayoutValidationDto>>> Validate(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<LayoutValidationDto>(new ValidateLayout(id), cancellationToken));

    /// <summary>Copies the effective standard to the company (201); 409 when a copy exists or no standard is installed.</summary>
    [HttpPost("{kind}/customise")]
    [HasPermission(ReportingPermissions.LayoutConfigure)]
    public async Task<ActionResult<ApiResponse<StatementLayoutDto>>> Customise(string kind, CancellationToken cancellationToken)
    {
        var layout = await bus.InvokeAsync<StatementLayoutDto>(new CustomiseLayout(kind), cancellationToken);
        return CreatedResponse($"/api/v1/reports/layouts/{layout.Id}", layout);
    }

    /// <summary>Replaces the line tree of the company copy (validated; 409 for a stale row version or a standard layout).</summary>
    [HttpPut("{id:guid}")]
    [HasPermission(ReportingPermissions.LayoutConfigure)]
    public async Task<ActionResult<ApiResponse<StatementLayoutDto>>> Update(Guid id, [FromBody] UpdateLayoutRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<StatementLayoutDto>(new UpdateLayout(id, request.Lines, request.RowVersion), cancellationToken));

    /// <summary>Deletes the company copy; answers the standard now in use (none while no standard is installed).</summary>
    [HttpPost("{id:guid}/reset")]
    [HasPermission(ReportingPermissions.LayoutConfigure)]
    public async Task<ActionResult<ApiResponse<LayoutResetDto>>> Reset(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<LayoutResetDto>(new ResetLayout(id), cancellationToken));
}
