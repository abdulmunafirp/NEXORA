using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.UserAdmin.Application.Organizations;
using Wolverine;

namespace Nexora.UserAdmin.Api.Controllers;

/// <summary>Body of a unit type update.</summary>
public sealed record UpdateOrganizationUnitTypeRequest(
    string Name,
    bool IsFinancialEntity,
    int SortOrder,
    IReadOnlyList<Guid> AllowedParentTypeIds,
    uint RowVersion);

/// <summary>Configurable hierarchy levels (OrganizationManagement.md §1.1).</summary>
[Route("api/v1/organization-unit-types")]
public sealed class OrganizationUnitTypesController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>All unit types with their allowed parent types.</summary>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet]
    [HasPermission(OrganizationPermissions.View)]
    [ProducesResponseType<ApiResponse<IReadOnlyList<OrganizationUnitTypeDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OrganizationUnitTypeDto>>>> List(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<OrganizationUnitTypeDto>>(new ListOrganizationUnitTypes(), cancellationToken));

    /// <summary>All unit types for an export (CSV/PDF built by the client), up to <c>Export:MaxRows</c>. Audited.</summary>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("export")]
    [HasPermission(OrganizationPermissions.Export)]
    [ProducesResponseType<ApiResponse<ExportResult<OrganizationUnitTypeDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<ExportResult<OrganizationUnitTypeDto>>>> Export(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<OrganizationUnitTypeDto>>(new ExportOrganizationUnitTypes(), cancellationToken));

    /// <summary>Adds a unit type.</summary>
    /// <param name="command">Type to create (code is immutable afterwards).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPost]
    [HasPermission(OrganizationPermissions.Configure)]
    [ProducesResponseType<ApiResponse<OrganizationUnitTypeDto>>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ApiResponse<OrganizationUnitTypeDto>>> Create([FromBody] CreateOrganizationUnitType command, CancellationToken cancellationToken)
    {
        var type = await bus.InvokeAsync<OrganizationUnitTypeDto>(command, cancellationToken);
        return CreatedResponse($"/api/v1/organization-unit-types/{type.Id}", type);
    }

    /// <summary>Renames a type or changes its order, financial flag (only while unused) and allowed parents.</summary>
    /// <param name="id">Type id.</param>
    /// <param name="request">New values and the row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPut("{id:guid}")]
    [HasPermission(OrganizationPermissions.Configure)]
    [ProducesResponseType<ApiResponse<OrganizationUnitTypeDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<OrganizationUnitTypeDto>>> Update(Guid id, [FromBody] UpdateOrganizationUnitTypeRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OrganizationUnitTypeDto>(
            new UpdateOrganizationUnitType(id, request.Name, request.IsFinancialEntity, request.SortOrder, request.AllowedParentTypeIds, request.RowVersion),
            cancellationToken));

    /// <summary>Deactivates an unused type.</summary>
    /// <param name="id">Type id.</param>
    /// <param name="request">Row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPost("{id:guid}/deactivate")]
    [HasPermission(OrganizationPermissions.Configure)]
    [ProducesResponseType<ApiResponse<OrganizationUnitTypeDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<OrganizationUnitTypeDto>>> Deactivate(Guid id, [FromBody] RowVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OrganizationUnitTypeDto>(new DeactivateOrganizationUnitType(id, request.RowVersion), cancellationToken));

    /// <summary>Reactivates a type.</summary>
    /// <param name="id">Type id.</param>
    /// <param name="request">Row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPost("{id:guid}/reactivate")]
    [HasPermission(OrganizationPermissions.Configure)]
    [ProducesResponseType<ApiResponse<OrganizationUnitTypeDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<OrganizationUnitTypeDto>>> Reactivate(Guid id, [FromBody] RowVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OrganizationUnitTypeDto>(new ReactivateOrganizationUnitType(id, request.RowVersion), cancellationToken));
}

/// <summary>ISO 4217 currencies for base-currency selection.</summary>
[Route("api/v1/currencies")]
public sealed class CurrenciesController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Currencies (active only by default).</summary>
    /// <param name="activeOnly">Only currencies selectable for new companies.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet]
    [HasPermission(OrganizationPermissions.View)]
    [ProducesResponseType<ApiResponse<IReadOnlyList<CurrencyDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CurrencyDto>>>> List([FromQuery] bool activeOnly = true, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<CurrencyDto>>(new ListCurrencies(activeOnly), cancellationToken));
}
