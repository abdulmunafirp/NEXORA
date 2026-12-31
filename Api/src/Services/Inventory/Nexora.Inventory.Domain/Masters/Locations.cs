using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Masters;

/// <summary>Location types (InventoryMasters.md §1.5).</summary>
public static class LocationTypes
{
    public const string Showroom = "Showroom";
    public const string Counter = "Counter";
    public const string Safe = "Safe";
    public const string Karigar = "Karigar";
    public const string InTransit = "InTransit";
    public const string Melting = "Melting";

    /// <summary>Code of the in-transit location created with every warehouse.</summary>
    public const string TransitCode = "TRANSIT";

    public static IReadOnlyList<string> All { get; } = [Showroom, Counter, Safe, Karigar, InTransit, Melting];

    /// <summary>Types a user may create (the in-transit location comes with its warehouse).</summary>
    public static IReadOnlyList<string> Creatable { get; } = [Showroom, Counter, Safe, Karigar, Melting];
}

/// <summary>A warehouse of a branch (InventoryMasters.md §1.5); branch-scoped.</summary>
public sealed class Warehouse : AuditableAggregateRoot<Guid>, IUnitScoped
{
    private Warehouse()
    {
    }

    public Guid OrganizationId { get; private set; }

    /// <summary>The branch (column <c>unit_id</c>).</summary>
    public Guid OrganizationUnitId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static Warehouse Create(Guid organizationId, Guid unitId, string code, string name)
    {
        var warehouse = new Warehouse { Id = Guid.CreateVersion7(), OrganizationId = organizationId, OrganizationUnitId = unitId, Active = true };
        warehouse.Apply(code, name);
        return warehouse;
    }

    public void Apply(string code, string name)
    {
        Code = MasterText.Code(code);
        Name = MasterText.Name(name);
    }

    public void SetActive(bool active) => Active = active;

    /// <summary>The in-transit location every warehouse has (created with it).</summary>
    public Location TransitLocation() => Location.Create(this, LocationTypes.TransitCode, "In transit", LocationTypes.InTransit, null, allowTransit: true);
}

/// <summary>A location inside a warehouse (InventoryMasters.md §1.5); branch-scoped through the warehouse's unit.</summary>
public sealed class Location : AuditableAggregateRoot<Guid>, IUnitScoped
{
    private Location()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid WarehouseId { get; private set; }

    /// <summary>The warehouse's branch (column <c>unit_id</c>).</summary>
    public Guid OrganizationUnitId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string Type { get; private set; } = LocationTypes.Showroom;

    public Guid? PartyId { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static Location Create(Warehouse warehouse, string code, string name, string type, Guid? partyId, bool allowTransit = false)
    {
        ArgumentNullException.ThrowIfNull(warehouse);
        if (!(allowTransit ? LocationTypes.All : LocationTypes.Creatable).Contains(type))
        {
            throw new DomainException(InventoryErrors.LocationTypeInvalid, "The type is Showroom, Counter, Safe, Karigar or Melting (the in-transit location comes with its warehouse).");
        }

        var location = new Location
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = warehouse.OrganizationId,
            WarehouseId = warehouse.Id,
            OrganizationUnitId = warehouse.OrganizationUnitId,
            Type = type,
            Active = true,
        };
        location.Apply(code, name, partyId);
        return location;
    }

    public void Apply(string code, string name, Guid? partyId)
    {
        if ((Type == LocationTypes.Karigar) != partyId.HasValue)
        {
            throw new DomainException(InventoryErrors.PartyInvalid, Type == LocationTypes.Karigar
                ? "A karigar location needs the karigar (a job-worker party)."
                : "Only karigar locations have a party.");
        }

        if (Type == LocationTypes.InTransit && !string.Equals(MasterText.Code(code), LocationTypes.TransitCode, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException(InventoryErrors.LocationTypeInvalid, "The in-transit location keeps its code.");
        }

        Code = MasterText.Code(code);
        Name = MasterText.Name(name);
        PartyId = partyId;
    }

    public void SetActive(bool active, bool warehouseActive)
    {
        if (!active && Type == LocationTypes.InTransit && warehouseActive)
        {
            throw new DomainException(InventoryErrors.LocationInUse, "The in-transit location stays active while its warehouse is active.");
        }

        Active = active;
    }
}
