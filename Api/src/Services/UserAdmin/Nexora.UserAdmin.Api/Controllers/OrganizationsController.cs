using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.UserAdmin.Application.Organizations;
using Wolverine;

namespace Nexora.UserAdmin.Api.Controllers;

/// <summary>Body of an organisation unit update. <c>RowVersion</c> is the value returned by the last read.</summary>
public sealed record UpdateOrganizationUnitRequest(
    string Name,
    string? LegalName,
    string? RegistrationNumber,
    string? BaseCurrencyCode,
    IReadOnlyList<AddressInput>? Addresses,
    uint RowVersion);

/// <summary>Body of a status change (optimistic concurrency).</summary>
public sealed record RowVersionRequest(uint RowVersion);

/// <summary>Organisation hierarchy (OrganizationManagement.md §1.2). Units are deactivated, never deleted.</summary>
[Route("api/v1/organizations")]
public sealed class OrganizationsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Address types a unit's addresses may use (Registered, Billing, Shipping, Correspondence), in display order.</summary>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("address-types")]
    [HasPermission(OrganizationPermissions.View)]
    [ProducesResponseType<ApiResponse<IReadOnlyList<AddressTypeDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AddressTypeDto>>>> AddressTypes(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<AddressTypeDto>>(new ListOrganizationAddressTypes(), cancellationToken));

    /// <summary>The whole organisation tree.</summary>
    /// <param name="includeInactive">Include inactive units (default true).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("tree")]
    [HasPermission(OrganizationPermissions.View)]
    [ProducesResponseType<ApiResponse<IReadOnlyList<OrganizationTreeNode>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OrganizationTreeNode>>>> Tree(
        [FromQuery] bool includeInactive = true,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<OrganizationTreeNode>>(new GetOrganizationTree(includeInactive), cancellationToken));

    /// <summary>Searches units by code or name.</summary>
    /// <param name="search">Part of the code or name (case-insensitive).</param>
    /// <param name="typeCode">Unit type code, e.g. <c>BRANCH</c>.</param>
    /// <param name="active">Only active (<c>true</c>) or inactive (<c>false</c>) units; omit for both.</param>
    /// <param name="pageNumber">Page number, starting at 1.</param>
    /// <param name="pageSize">Units per page (1–100).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet]
    [HasPermission(OrganizationPermissions.View)]
    [ProducesResponseType<ApiResponse<PagedResult<OrganizationUnitDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<OrganizationUnitDto>>>> Search(
        [FromQuery] string? search,
        [FromQuery] string? typeCode,
        [FromQuery] bool? active,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<OrganizationUnitDto>>(new SearchOrganizationUnits(search, typeCode, active, pageNumber, pageSize), cancellationToken));

    /// <summary>One organisation unit.</summary>
    /// <param name="id">Unit id.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="404">Unknown unit.</response>
    [HttpGet("{id:guid}")]
    [HasPermission(OrganizationPermissions.View)]
    [ProducesResponseType<ApiResponse<OrganizationUnitDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<OrganizationUnitDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OrganizationUnitDto>(new GetOrganizationUnit(id), cancellationToken));

    /// <summary>Direct children of a unit.</summary>
    /// <param name="id">Parent unit id.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("{id:guid}/children")]
    [HasPermission(OrganizationPermissions.View)]
    [ProducesResponseType<ApiResponse<IReadOnlyList<OrganizationUnitDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OrganizationUnitDto>>>> Children(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<OrganizationUnitDto>>(new GetOrganizationChildren(id), cancellationToken));

    /// <summary>Creates a unit under a parent.</summary>
    /// <remarks>
    /// Sample request (a branch under a company):
    ///
    ///     POST /api/v1/organizations
    ///     { "typeId": "…BRANCH type id…", "parentId": "…company id…", "code": "AUH", "name": "Abu Dhabi Branch" }
    ///
    /// A financial entity (Company) needs <c>baseCurrencyCode</c>; other units must not have one.
    /// </remarks>
    /// <param name="command">Unit to create.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="201">Created.</response>
    /// <response code="400">Rule violation (parent type, currency, code format).</response>
    /// <response code="409">Duplicate code, or a second active root.</response>
    [HttpPost]
    [HasPermission(OrganizationPermissions.Create)]
    [ProducesResponseType<ApiResponse<OrganizationUnitDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<OrganizationUnitDto>>> Create([FromBody] CreateOrganizationUnit command, CancellationToken cancellationToken)
    {
        var unit = await bus.InvokeAsync<OrganizationUnitDto>(command, cancellationToken);
        return CreatedResponse($"/api/v1/organizations/{unit.Id}", unit);
    }

    /// <summary>Edits a unit's details (code, type and parent are immutable).</summary>
    /// <param name="id">Unit id.</param>
    /// <param name="request">New details and the row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="409">The unit changed since it was read (<c>concurrency_conflict</c>).</response>
    [HttpPut("{id:guid}")]
    [HasPermission(OrganizationPermissions.Edit)]
    [ProducesResponseType<ApiResponse<OrganizationUnitDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<OrganizationUnitDto>>> Update(Guid id, [FromBody] UpdateOrganizationUnitRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OrganizationUnitDto>(
            new UpdateOrganizationUnit(id, request.Name, request.LegalName, request.RegistrationNumber, request.BaseCurrencyCode, request.Addresses, request.RowVersion),
            cancellationToken));

    /// <summary>Deactivates a unit (409 while it has active children or active user assignments).</summary>
    /// <param name="id">Unit id.</param>
    /// <param name="request">Row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPost("{id:guid}/deactivate")]
    [HasPermission(OrganizationPermissions.Deactivate)]
    [ProducesResponseType<ApiResponse<OrganizationUnitDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<OrganizationUnitDto>>> Deactivate(Guid id, [FromBody] RowVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OrganizationUnitDto>(new DeactivateOrganizationUnit(id, request.RowVersion), cancellationToken));

    /// <summary>Reactivates a unit (its parent must be active).</summary>
    /// <param name="id">Unit id.</param>
    /// <param name="request">Row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPost("{id:guid}/reactivate")]
    [HasPermission(OrganizationPermissions.Deactivate)]
    [ProducesResponseType<ApiResponse<OrganizationUnitDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<OrganizationUnitDto>>> Reactivate(Guid id, [FromBody] RowVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<OrganizationUnitDto>(new ReactivateOrganizationUnit(id, request.RowVersion), cancellationToken));
}
