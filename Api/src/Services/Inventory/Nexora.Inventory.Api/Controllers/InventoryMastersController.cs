using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Masters;
using Wolverine;

namespace Nexora.Inventory.Api.Controllers;

/// <summary>Body of a code / name change of a metal.</summary>
public sealed record MetalRequest(string Code, string Name, uint RowVersion);

/// <summary>Body of every <c>…/{id}/status</c>: the new state and the row version the client read.</summary>
public sealed record StatusRequest(bool Active, uint RowVersion);

/// <summary>Body of <c>POST /purities</c>.</summary>
public sealed record CreatePurityRequest(Guid MetalId, PurityInput Purity);

public sealed record UpdatePurityRequest(PurityInput Purity, uint RowVersion);

public sealed record UpdateCategoryRequest(CategoryInput Category, uint RowVersion);

public sealed record UpdateMainCategoryRequest(MainCategoryInput Category, uint RowVersion);

public sealed record UpdateDesignRequest(DesignInput Design, uint RowVersion);

public sealed record UpdateWarehouseRequest(string Code, string Name, uint RowVersion);

public sealed record UpdateLocationRequest(string Code, string Name, Guid? PartyId, uint RowVersion);

/// <summary>
/// Inventory masters of the active company (InventoryMasters.md §1.2–§1.5): metals and purities, item categories, designs,
/// warehouses and locations (branch-scoped), the template. View: <c>inventory.master.view</c>; changes:
/// <c>inventory.master.configure</c> (audited).
/// </summary>
[Route("api/v1/inventory")]
public sealed class InventoryMastersController(IMessageBus bus) : ApiControllerBase
{
    [HttpPost("apply-template")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<TemplateResultDto>>> ApplyTemplate(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<TemplateResultDto>(new ApplyInventoryTemplate(), cancellationToken));

    [HttpGet("metals")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MetalDto>>>> Metals(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<MetalDto>>(new ListMetals(), cancellationToken));

    [HttpPost("metals")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<MetalDto>>> CreateMetal(CreateMetal command, CancellationToken cancellationToken) =>
        CreatedItem(await bus.InvokeAsync<MetalDto>(command, cancellationToken), d => d.Id);

    [HttpPut("metals/{id:guid}")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<MetalDto>>> UpdateMetal(Guid id, MetalRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalDto>(new UpdateMetal(id, request.Code, request.Name, request.RowVersion), cancellationToken));

    [HttpPut("metals/{id:guid}/status")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<MetalDto>>> MetalStatus(Guid id, StatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MetalDto>(new SetMetalStatus(id, request.Active, request.RowVersion), cancellationToken));

    [HttpGet("purities")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PurityDto>>>> Purities([FromQuery] Guid? metalId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PurityDto>>(new ListPurities(metalId), cancellationToken));

    [HttpPost("purities")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<PurityDto>>> CreatePurity(CreatePurityRequest request, CancellationToken cancellationToken) =>
        CreatedItem(await bus.InvokeAsync<PurityDto>(new CreatePurity(request.MetalId, request.Purity), cancellationToken), d => d.Id);

    [HttpPut("purities/{id:guid}")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<PurityDto>>> UpdatePurity(Guid id, UpdatePurityRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PurityDto>(new UpdatePurity(id, request.Purity, request.RowVersion), cancellationToken));

    [HttpPut("purities/{id:guid}/status")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<PurityDto>>> PurityStatus(Guid id, StatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<PurityDto>(new SetPurityStatus(id, request.Active, request.RowVersion), cancellationToken));

    [HttpGet("main-categories")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MainCategoryDto>>>> MainCategories(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<MainCategoryDto>>(new ListMainCategories(), cancellationToken));

    [HttpPost("main-categories")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<MainCategoryDto>>> CreateMainCategory(MainCategoryInput category, CancellationToken cancellationToken) =>
        CreatedItem(await bus.InvokeAsync<MainCategoryDto>(new CreateMainCategory(category), cancellationToken), d => d.Id);

    [HttpPut("main-categories/{id:guid}")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<MainCategoryDto>>> UpdateMainCategory(Guid id, UpdateMainCategoryRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MainCategoryDto>(new UpdateMainCategory(id, request.Category, request.RowVersion), cancellationToken));

    [HttpPut("main-categories/{id:guid}/status")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<MainCategoryDto>>> MainCategoryStatus(Guid id, StatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MainCategoryDto>(new SetMainCategoryStatus(id, request.Active, request.RowVersion), cancellationToken));

    [HttpGet("categories")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CategoryDto>>>> Categories(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<CategoryDto>>(new ListCategories(), cancellationToken));

    [HttpGet("categories/export")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<ExportResult<CategoryDto>>>> ExportCategories(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<CategoryDto>>(new ExportCategories(), cancellationToken));

    [HttpPost("categories")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<CategoryDto>>> CreateCategory(CategoryInput category, CancellationToken cancellationToken) =>
        CreatedItem(await bus.InvokeAsync<CategoryDto>(new CreateCategory(category), cancellationToken), d => d.Id);

    [HttpPut("categories/{id:guid}")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<CategoryDto>>> UpdateCategory(Guid id, UpdateCategoryRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CategoryDto>(new UpdateCategory(id, request.Category, request.RowVersion), cancellationToken));

    [HttpPut("categories/{id:guid}/status")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<CategoryDto>>> CategoryStatus(Guid id, StatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<CategoryDto>(new SetCategoryStatus(id, request.Active, request.RowVersion), cancellationToken));

    [HttpGet("designs")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DesignDto>>>> Designs([FromQuery] string? q, [FromQuery] int limit = ListDesignsValidator.MaxLimit, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<DesignDto>>(new ListDesigns(q, false, limit), cancellationToken));

    /// <summary>Type-ahead of active designs (code or name contains <paramref name="q"/>).</summary>
    [HttpGet("designs/lookup")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DesignDto>>>> LookupDesigns([FromQuery] string? q, [FromQuery] int limit = 20, CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<DesignDto>>(new ListDesigns(q, true, limit), cancellationToken));

    [HttpGet("designs/export")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<ExportResult<DesignDto>>>> ExportDesigns([FromQuery] string? q, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<DesignDto>>(new ExportDesigns(q), cancellationToken));

    [HttpPost("designs")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<DesignDto>>> CreateDesign(DesignInput design, CancellationToken cancellationToken) =>
        CreatedItem(await bus.InvokeAsync<DesignDto>(new CreateDesign(design), cancellationToken), d => d.Id);

    [HttpPut("designs/{id:guid}")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<DesignDto>>> UpdateDesign(Guid id, UpdateDesignRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<DesignDto>(new UpdateDesign(id, request.Design, request.RowVersion), cancellationToken));

    [HttpPut("designs/{id:guid}/status")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<DesignDto>>> DesignStatus(Guid id, StatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<DesignDto>(new SetDesignStatus(id, request.Active, request.RowVersion), cancellationToken));

    /// <summary>The company and its units (warehouse form).</summary>
    private ActionResult<ApiResponse<T>> CreatedItem<T>(T dto, Func<T, Guid> id) => CreatedResponse($"{Request.Path.Value?.TrimEnd('/')}/{id(dto)}", dto);

    [HttpGet("form/units")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<UnitOptionDto>>>> Units(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<UnitOptionDto>>(new GetUnitOptions(), cancellationToken));

    [HttpGet("warehouses")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<WarehouseDto>>>> Warehouses(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<WarehouseDto>>(new ListWarehouses(), cancellationToken));

    [HttpPost("warehouses")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<WarehouseDto>>> CreateWarehouse(CreateWarehouse command, CancellationToken cancellationToken) =>
        CreatedItem(await bus.InvokeAsync<WarehouseDto>(command, cancellationToken), d => d.Id);

    [HttpPut("warehouses/{id:guid}")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<WarehouseDto>>> UpdateWarehouse(Guid id, UpdateWarehouseRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<WarehouseDto>(new UpdateWarehouse(id, request.Code, request.Name, request.RowVersion), cancellationToken));

    [HttpPut("warehouses/{id:guid}/status")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<WarehouseDto>>> WarehouseStatus(Guid id, StatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<WarehouseDto>(new SetWarehouseStatus(id, request.Active, request.RowVersion), cancellationToken));

    [HttpGet("locations")]
    [HasPermission(InventoryPermissions.MasterView)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<LocationDto>>>> Locations([FromQuery] Guid? warehouseId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<LocationDto>>(new ListLocations(warehouseId), cancellationToken));

    [HttpPost("locations")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<LocationDto>>> CreateLocation(CreateLocation command, CancellationToken cancellationToken) =>
        CreatedItem(await bus.InvokeAsync<LocationDto>(command, cancellationToken), d => d.Id);

    [HttpPut("locations/{id:guid}")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<LocationDto>>> UpdateLocation(Guid id, UpdateLocationRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<LocationDto>(new UpdateLocation(id, request.Code, request.Name, request.PartyId, request.RowVersion), cancellationToken));

    [HttpPut("locations/{id:guid}/status")]
    [HasPermission(InventoryPermissions.MasterConfigure)]
    public async Task<ActionResult<ApiResponse<LocationDto>>> LocationStatus(Guid id, StatusRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<LocationDto>(new SetLocationStatus(id, request.Active, request.RowVersion), cancellationToken));
}
