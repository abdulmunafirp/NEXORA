using Nexora.Inventory.Application.Organizations;

namespace Nexora.Inventory.Application.Masters;

/// <summary>A purity for the gRPC <c>CategoryLookup.GetPurities</c> (Phase4_C5_Task_Plan.md Y18).</summary>
public sealed record PurityLookupDto(Guid Id, Guid MetalId, string MetalCode, string Code, string Name, decimal PurityPercent, bool IsRateBasis, bool Active);

/// <summary>A stock location with its warehouse for the gRPC <c>CategoryLookup.GetLocations</c> (Y18).</summary>
public sealed record LocationLookupDto(Guid Id, string Code, string Name, string LocationType, Guid WarehouseId, string WarehouseName, Guid UnitId, bool Active);

/// <summary>Purities of a company (one metal when <paramref name="MetalId"/> is set; inactive included).</summary>
public sealed record LookupPurities(Guid OrganizationId, Guid? MetalId);

public static class LookupPuritiesHandler
{
    public static async Task<IReadOnlyList<PurityLookupDto>> Handle(LookupPurities query, CompanyGuard guard, IMasterRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.CompanyAsync(query.OrganizationId, cancellationToken);
        var metals = (await repository.ListMetalsAsync(company.Id, cancellationToken)).ToDictionary(m => m.Id);
        return (await repository.ListPuritiesAsync(company.Id, cancellationToken))
            .Where(p => query.MetalId is null || p.MetalId == query.MetalId)
            .OrderBy(p => metals.TryGetValue(p.MetalId, out var m) ? m.Code : string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.SortOrder).ThenBy(p => p.Code, StringComparer.OrdinalIgnoreCase)
            .Select(p => new PurityLookupDto(p.Id, p.MetalId, metals.TryGetValue(p.MetalId, out var m) ? m.Code : string.Empty, p.Code, p.Name, p.PurityPercent, p.IsRateBasis, p.Active))
            .ToList();
    }
}

/// <summary>Locations of a company (one branch when <paramref name="UnitId"/> is set; the given ids when any; inactive included).</summary>
/// <remarks>The caller (service client) runs without data scope: every read filters by the company.</remarks>
public sealed record LookupLocations(Guid OrganizationId, Guid? UnitId, IReadOnlyList<Guid> Ids);

public static class LookupLocationsHandler
{
    public static async Task<IReadOnlyList<LocationLookupDto>> Handle(LookupLocations query, CompanyGuard guard, ILocationRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.CompanyAsync(query.OrganizationId, cancellationToken);
        var warehouses = (await repository.ListWarehousesAsync(company.Id, cancellationToken)).ToDictionary(w => w.Id);
        return (await repository.ListLocationsAsync(company.Id, null, cancellationToken))
            .Where(l => (query.UnitId is null || l.OrganizationUnitId == query.UnitId) && (query.Ids.Count == 0 || query.Ids.Contains(l.Id)))
            .OrderBy(l => warehouses.TryGetValue(l.WarehouseId, out var w) ? w.Code : string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.Code, StringComparer.OrdinalIgnoreCase)
            .Select(l => new LocationLookupDto(l.Id, l.Code, l.Name, l.Type, l.WarehouseId, warehouses.TryGetValue(l.WarehouseId, out var w) ? w.Name : string.Empty,
                l.OrganizationUnitId, l.Active))
            .ToList();
    }
}
