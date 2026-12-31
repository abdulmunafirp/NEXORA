using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Application.Stock;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Organizations;

namespace Nexora.Inventory.Application.Masters;

public sealed record ListWarehouses;

public sealed record CreateWarehouse(Guid UnitId, string Code, string Name);

public sealed record UpdateWarehouse(Guid Id, string Code, string Name, uint RowVersion);

public sealed record SetWarehouseStatus(Guid Id, bool Active, uint RowVersion);

public sealed record ListLocations(Guid? WarehouseId);

public sealed record CreateLocation(Guid WarehouseId, string Code, string Name, string Type, Guid? PartyId);

public sealed record UpdateLocation(Guid Id, string Code, string Name, Guid? PartyId, uint RowVersion);

public sealed record SetLocationStatus(Guid Id, bool Active, uint RowVersion);

/// <summary>Units of the company for the warehouse form (the company and the units below it).</summary>
public sealed record GetUnitOptions;

public sealed record UnitOptionDto(Guid Id, string Code, string Name, Guid? ParentId, bool IsFinancialEntity, bool Active);

public sealed record WarehouseDto(Guid Id, Guid UnitId, string? UnitCode, string? UnitName, string Code, string Name, bool Active, uint RowVersion);

public sealed record LocationDto(
    Guid Id, Guid WarehouseId, string? WarehouseCode, Guid UnitId, string Code, string Name, string Type, Guid? PartyId, string? PartyName, bool Active, uint RowVersion);

/// <summary>Warehouses per branch and their locations (InventoryMasters.md §1.5); branch-scoped through the data-scope filter.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class LocationService(
    CompanyGuard guard, InventoryOrganizationResolver resolver, IInventoryOrganizationRepository organizations, ILocationRepository repository, IPartyFacts parties,
    IAuditPublisher audit, IUnitOfWork unitOfWork, IStockRepository stock)
{
    public async Task<IReadOnlyList<UnitOptionDto>> UnitOptionsAsync(CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return (await organizations.ListSubtreeAsync(company, cancellationToken))
            .OrderBy(u => u.Path, StringComparer.Ordinal)
            .Select(u => new UnitOptionDto(u.Id, u.Code, u.Name, u.ParentId, u.IsFinancialEntity, u.Active))
            .ToList();
    }

    public async Task<IReadOnlyList<WarehouseDto>> ListWarehousesAsync(CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var units = await UnitsAsync(company, cancellationToken);
        return (await repository.ListWarehousesAsync(company.Id, cancellationToken))
            .OrderBy(w => w.Code, StringComparer.OrdinalIgnoreCase)
            .Select(w => ToDto(w, units.GetValueOrDefault(w.OrganizationUnitId)))
            .ToList();
    }

    public async Task<IReadOnlyList<LocationDto>> ListLocationsAsync(Guid? warehouseId, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var warehouses = (await repository.ListWarehousesAsync(company.Id, cancellationToken)).ToDictionary(w => w.Id);
        var locations = await repository.ListLocationsAsync(company.Id, warehouseId, cancellationToken);
        var names = await PartyNamesAsync(company.Id, locations, cancellationToken);
        return locations
            .OrderBy(l => warehouses.GetValueOrDefault(l.WarehouseId)?.Code, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Code, StringComparer.OrdinalIgnoreCase)
            .Select(l => ToDto(l, warehouses.GetValueOrDefault(l.WarehouseId), l.PartyId is { } p ? names.GetValueOrDefault(p) : null))
            .ToList();
    }

    public Task<WarehouseDto> CreateWarehouseAsync(CreateWarehouse command, CancellationToken cancellationToken) => MasterErrors.RunAsync("warehouse", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var unit = await resolver.RequireUnitAsync(company, command.UnitId, "unitId", cancellationToken);
        if (await repository.WarehouseCodeExistsAsync(company.Id, command.Code?.Trim() ?? string.Empty, null, cancellationToken))
        {
            throw MasterErrors.Conflict(InventoryErrors.CodeDuplicate, "The warehouse code is already used in the company.");
        }

        var warehouse = Warehouse.Create(company.Id, unit.Id, command.Code!, command.Name);
        var transit = warehouse.TransitLocation();
        repository.Add(warehouse);
        repository.Add(transit);
        await audit.RecordAsync(InventoryAudit.Entry("inventory.warehouse.created", $"Warehouse {warehouse.Code} created for {unit.Code}.", "Warehouse", warehouse.Id, null, Snapshot(warehouse)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(warehouse, unit);
    });

    public Task<WarehouseDto> UpdateWarehouseAsync(UpdateWarehouse command, CancellationToken cancellationToken) => MasterErrors.RunAsync("warehouse", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var warehouse = await RequireWarehouseAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, warehouse, warehouse.RowVersion, command.RowVersion, "warehouse");
        if (await repository.WarehouseCodeExistsAsync(company.Id, command.Code?.Trim() ?? string.Empty, warehouse.Id, cancellationToken))
        {
            throw MasterErrors.Conflict(InventoryErrors.CodeDuplicate, "The warehouse code is already used in the company.");
        }

        var before = Snapshot(warehouse);
        warehouse.Apply(command.Code!, command.Name);
        await audit.RecordAsync(InventoryAudit.Entry("inventory.warehouse.updated", $"Warehouse {warehouse.Code} changed.", "Warehouse", warehouse.Id, before, Snapshot(warehouse)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(warehouse, await organizations.GetAsync(warehouse.OrganizationUnitId, cancellationToken));
    });

    public Task<WarehouseDto> SetWarehouseStatusAsync(SetWarehouseStatus command, CancellationToken cancellationToken) => MasterErrors.RunAsync("warehouse", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var warehouse = await RequireWarehouseAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, warehouse, warehouse.RowVersion, command.RowVersion, "warehouse");
        if (command.Active)
        {
            await resolver.RequireUnitAsync(company, warehouse.OrganizationUnitId, "unitId", cancellationToken);
        }

        var before = Snapshot(warehouse);
        warehouse.SetActive(command.Active);

        // The in-transit location follows its warehouse (stock checks come with C4).
        foreach (var transit in (await repository.ListLocationsAsync(company.Id, warehouse.Id, cancellationToken)).Where(l => l.Type == LocationTypes.InTransit))
        {
            transit.SetActive(command.Active, warehouseActive: command.Active);
        }

        var action = command.Active ? "inventory.warehouse.reactivated" : "inventory.warehouse.deactivated";
        await audit.RecordAsync(InventoryAudit.Entry(action, $"Warehouse {warehouse.Code} {(command.Active ? "reactivated" : "deactivated")}.", "Warehouse", warehouse.Id, before, Snapshot(warehouse)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(warehouse, await organizations.GetAsync(warehouse.OrganizationUnitId, cancellationToken));
    });

    public Task<LocationDto> CreateLocationAsync(CreateLocation command, CancellationToken cancellationToken) => MasterErrors.RunAsync("location", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var warehouse = await repository.GetWarehouseAsync(company.Id, command.WarehouseId, cancellationToken);
        if (warehouse is not { Active: true })
        {
            throw InventoryValidation.Invalid(InventoryErrors.WarehouseInvalid, "warehouseId", "Choose an active warehouse.");
        }

        var location = Location.Create(warehouse, command.Code, command.Name, command.Type, command.PartyId);
        var partyName = await CheckKarigarAsync(company.Id, location, cancellationToken);
        repository.Add(location);
        await audit.RecordAsync(InventoryAudit.Entry("inventory.location.created", $"Location {warehouse.Code}/{location.Code} ({location.Type}) created.", "Location", location.Id, null, Snapshot(location)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(location, warehouse, partyName);
    });

    public Task<LocationDto> UpdateLocationAsync(UpdateLocation command, CancellationToken cancellationToken) => MasterErrors.RunAsync("location", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var location = await RequireLocationAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, location, location.RowVersion, command.RowVersion, "location");
        var warehouse = await RequireWarehouseAsync(company.Id, location.WarehouseId, cancellationToken);
        var before = Snapshot(location);
        var partyChanged = location.PartyId != command.PartyId;
        location.Apply(command.Code, command.Name, command.PartyId);
        var partyName = partyChanged ? await CheckKarigarAsync(company.Id, location, cancellationToken) : null;
        await audit.RecordAsync(InventoryAudit.Entry("inventory.location.updated", $"Location {warehouse.Code}/{location.Code} changed.", "Location", location.Id, before, Snapshot(location)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(location, warehouse, partyName);
    });

    public Task<LocationDto> SetLocationStatusAsync(SetLocationStatus command, CancellationToken cancellationToken) => MasterErrors.RunAsync("location", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var location = await RequireLocationAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, location, location.RowVersion, command.RowVersion, "location");
        var warehouse = await RequireWarehouseAsync(company.Id, location.WarehouseId, cancellationToken);
        if (command.Active && !warehouse.Active)
        {
            throw InventoryValidation.Invalid(InventoryErrors.WarehouseInvalid, "warehouseId", "Reactivate the warehouse first.");
        }

        if (!command.Active && location.Active && await stock.LocationHoldsStockAsync(location.Id, cancellationToken))
        {
            throw MasterErrors.Conflict(InventoryErrors.LocationInUse, "The location holds stock or has an open stock count: move the stock or close the count first.");
        }

        var partyName = command.Active && !location.Active ? await CheckKarigarAsync(company.Id, location, cancellationToken) : null;
        var before = Snapshot(location);
        location.SetActive(command.Active, warehouse.Active);
        var action = command.Active ? "inventory.location.reactivated" : "inventory.location.deactivated";
        await audit.RecordAsync(InventoryAudit.Entry(action, $"Location {warehouse.Code}/{location.Code} {(command.Active ? "reactivated" : "deactivated")}.", "Location", location.Id, before, Snapshot(location)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(location, warehouse, partyName);
    });

    /// <summary>A karigar location needs an active job-worker party of the company (Party unavailable → 503); returns its name.</summary>
    private async Task<string?> CheckKarigarAsync(Guid organizationId, Location location, CancellationToken cancellationToken)
    {
        if (location.PartyId is not { } partyId)
        {
            return null;
        }

        var party = await parties.GetAsync(organizationId, partyId, cancellationToken);
        return party is { Found: true, Active: true, SupplierType: PartyContractValues.JobWorker }
            ? party.Name
            : throw InventoryValidation.Invalid(InventoryErrors.PartyInvalid, "partyId", "Choose an active job-worker party (supplier type JobWorker).");
    }

    private async Task<IReadOnlyDictionary<Guid, string>> PartyNamesAsync(Guid organizationId, IReadOnlyList<Location> locations, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string>();
        foreach (var partyId in locations.Where(l => l.PartyId is not null).Select(l => l.PartyId!.Value).Distinct())
        {
            try
            {
                var party = await parties.GetAsync(organizationId, partyId, cancellationToken);
                if (party.Found)
                {
                    names[partyId] = party.Name;
                }
            }
            catch (DependencyUnavailableException)
            {
                // The list still answers without the names; the screen shows the id.
                break;
            }
        }

        return names;
    }

    private async Task<IReadOnlyDictionary<Guid, InventoryOrganization>> UnitsAsync(InventoryOrganization company, CancellationToken cancellationToken) =>
        (await organizations.ListSubtreeAsync(company, cancellationToken)).ToDictionary(u => u.Id);

    private static IReadOnlyDictionary<string, object?> Snapshot(Warehouse w) => new Dictionary<string, object?>
    {
        ["unitId"] = w.OrganizationUnitId,
        ["code"] = w.Code,
        ["name"] = w.Name,
        ["active"] = w.Active,
    };

    private static IReadOnlyDictionary<string, object?> Snapshot(Location l) => new Dictionary<string, object?>
    {
        ["warehouseId"] = l.WarehouseId,
        ["code"] = l.Code,
        ["name"] = l.Name,
        ["type"] = l.Type,
        ["partyId"] = l.PartyId,
        ["active"] = l.Active,
    };

    private static WarehouseDto ToDto(Warehouse w, InventoryOrganization? unit) => new(w.Id, w.OrganizationUnitId, unit?.Code, unit?.Name, w.Code, w.Name, w.Active, w.RowVersion);

    private static LocationDto ToDto(Location l, Warehouse? warehouse, string? partyName) =>
        new(l.Id, l.WarehouseId, warehouse?.Code, l.OrganizationUnitId, l.Code, l.Name, l.Type, l.PartyId, partyName, l.Active, l.RowVersion);

    private async Task<Warehouse> RequireWarehouseAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetWarehouseAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Warehouse", id);

    private async Task<Location> RequireLocationAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetLocationAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Location", id);
}

public static class LocationHandler
{
    public static Task<IReadOnlyList<UnitOptionDto>> Handle(GetUnitOptions query, LocationService service, CancellationToken cancellationToken) => service.UnitOptionsAsync(cancellationToken);

    public static Task<IReadOnlyList<WarehouseDto>> Handle(ListWarehouses query, LocationService service, CancellationToken cancellationToken) =>
        service.ListWarehousesAsync(cancellationToken);

    public static Task<WarehouseDto> Handle(CreateWarehouse command, LocationService service, CancellationToken cancellationToken) =>
        service.CreateWarehouseAsync(command, cancellationToken);

    public static Task<WarehouseDto> Handle(UpdateWarehouse command, LocationService service, CancellationToken cancellationToken) =>
        service.UpdateWarehouseAsync(command, cancellationToken);

    public static Task<WarehouseDto> Handle(SetWarehouseStatus command, LocationService service, CancellationToken cancellationToken) =>
        service.SetWarehouseStatusAsync(command, cancellationToken);

    public static Task<IReadOnlyList<LocationDto>> Handle(ListLocations query, LocationService service, CancellationToken cancellationToken) =>
        service.ListLocationsAsync(query.WarehouseId, cancellationToken);

    public static Task<LocationDto> Handle(CreateLocation command, LocationService service, CancellationToken cancellationToken) =>
        service.CreateLocationAsync(command, cancellationToken);

    public static Task<LocationDto> Handle(UpdateLocation command, LocationService service, CancellationToken cancellationToken) =>
        service.UpdateLocationAsync(command, cancellationToken);

    public static Task<LocationDto> Handle(SetLocationStatus command, LocationService service, CancellationToken cancellationToken) =>
        service.SetLocationStatusAsync(command, cancellationToken);
}
