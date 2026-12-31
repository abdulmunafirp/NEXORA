using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Masters;
using Wolverine;
using static Nexora.Inventory.Api.Grpc.InventoryGrpcCall;

namespace Nexora.Inventory.Api.Grpc;

/// <summary>
/// gRPC <c>CategoryLookup</c> (InventoryMasters.md §1.7): item categories with their pricing and tax defaults for Sales and
/// Purchasing. Service token with <c>inventory.master.view</c>, or a user token with it for its own organisation.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class CategoryLookupGrpcService(IMessageBus bus) : CategoryLookup.CategoryLookupBase
{
    public const int MaxIds = 500;

    public override async Task<GetCategoriesReply> GetCategories(GetCategoriesRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        if (request.CategoryIds.Count > MaxIds)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"At most {MaxIds} ids per call."));
        }

        var ids = request.CategoryIds.Select(id => ParseId(id, "category_ids")).Distinct().ToList();
        var categories = await RunAsync(context, organizationId, InventoryPermissions.MasterView, InventoryPermissions.MasterView,
            () => bus.InvokeAsync<IReadOnlyList<CategoryDto>>(new LookupCategories(organizationId, ids), context.CancellationToken));
        var reply = new GetCategoriesReply();
        reply.Categories.AddRange(categories.Select(c => new ItemCategory
        {
            Id = c.Id.ToString(),
            Code = c.Code,
            Name = c.Name,
            Kind = c.Kind,
            MetalId = c.MetalId?.ToString() ?? string.Empty,
            MetalCode = c.MetalCode ?? string.Empty,
            PurityId = c.PurityId?.ToString() ?? string.Empty,
            PurityCode = c.PurityCode ?? string.Empty,
            PurityPercent = c.PurityPercent is { } percent ? Number(percent) : string.Empty,
            MakingBasis = c.MakingBasis,
            MakingValue = Number(c.MakingValue),
            WastagePercent = Number(c.WastagePercent),
            HallmarkCharge = Number(c.HallmarkCharge),
            HuidRequired = c.HuidRequired,
            HsnCode = c.HsnCode ?? string.Empty,
            TaxCodeId = c.TaxCodeId?.ToString() ?? string.Empty,
            Active = c.Active,
            MainCategoryName = c.MainCategoryName ?? string.Empty,
        }));
        return reply;
    }

    /// <summary>Purities of the company (one metal when <c>metal_id</c> is set), for Purchasing and Sales (Phase4_C5_Task_Plan.md Y18).</summary>
    public override async Task<GetPuritiesReply> GetPurities(GetPuritiesRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        Guid? metalId = string.IsNullOrEmpty(request.MetalId) ? null : ParseId(request.MetalId, "metal_id");
        var purities = await RunAsync(context, organizationId, InventoryPermissions.MasterView, InventoryPermissions.MasterView,
            () => bus.InvokeAsync<IReadOnlyList<PurityLookupDto>>(new LookupPurities(organizationId, metalId), context.CancellationToken));
        var reply = new GetPuritiesReply();
        reply.Purities.AddRange(purities.Select(p => new Purity
        {
            Id = p.Id.ToString(),
            MetalId = p.MetalId.ToString(),
            MetalCode = p.MetalCode,
            Code = p.Code,
            Name = p.Name,
            PurityPercent = Number(p.PurityPercent),
            IsRateBasis = p.IsRateBasis,
            Active = p.Active,
        }));
        return reply;
    }

    /// <summary>Stock locations with their warehouse and branch (one branch when <c>unit_id</c> is set; the given ids when any).</summary>
    public override async Task<GetLocationsReply> GetLocations(GetLocationsRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        if (request.LocationIds.Count > MaxIds)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"At most {MaxIds} ids per call."));
        }

        Guid? unitId = string.IsNullOrEmpty(request.UnitId) ? null : ParseId(request.UnitId, "unit_id");
        var ids = request.LocationIds.Select(id => ParseId(id, "location_ids")).Distinct().ToList();
        var locations = await RunAsync(context, organizationId, InventoryPermissions.MasterView, InventoryPermissions.MasterView,
            () => bus.InvokeAsync<IReadOnlyList<LocationLookupDto>>(new LookupLocations(organizationId, unitId, ids), context.CancellationToken));
        var reply = new GetLocationsReply();
        reply.Locations.AddRange(locations.Select(l => new StockLocation
        {
            Id = l.Id.ToString(),
            Code = l.Code,
            Name = l.Name,
            LocationType = l.LocationType,
            WarehouseId = l.WarehouseId.ToString(),
            WarehouseName = l.WarehouseName,
            UnitId = l.UnitId.ToString(),
            Active = l.Active,
        }));
        return reply;
    }
}
