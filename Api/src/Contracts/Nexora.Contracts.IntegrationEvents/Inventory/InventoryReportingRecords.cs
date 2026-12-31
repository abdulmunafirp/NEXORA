namespace Nexora.Contracts.IntegrationEvents.Inventory;

/// <summary>
/// Phase 4 C12b (OperationalReports.md §1.1, E-C12-1): a metal as the Inventory <c>ReportingFeed</c> serves it (kind <c>Metals</c>) for the
/// Reporting inventory reference (report names). Company-level.
/// </summary>
/// <param name="Id">Metal.</param>
/// <param name="Code">Code (<c>GOLD</c>).</param>
/// <param name="Name">Name.</param>
/// <param name="Active">Whether the metal is active.</param>
public sealed record InventoryMetalRecordV1(Guid Id, string Code, string Name, bool Active);

/// <summary>C12b: a purity (kind <c>Purities</c>).</summary>
/// <param name="Id">Purity.</param>
/// <param name="MetalId">Its metal.</param>
/// <param name="Code">Code (<c>22K</c>).</param>
/// <param name="Name">Name.</param>
/// <param name="PurityPercent">Purity %.</param>
/// <param name="IsRateBasis">Whether it is the metal's rate basis.</param>
/// <param name="SortOrder">Display order.</param>
/// <param name="Active">Whether the purity is active.</param>
public sealed record InventoryPurityRecordV1(Guid Id, Guid MetalId, string Code, string Name, decimal PurityPercent, bool IsRateBasis, int SortOrder, bool Active);

/// <summary>C12b: an item category (kind <c>Categories</c>).</summary>
/// <param name="Id">Category.</param>
/// <param name="Code">Code.</param>
/// <param name="Name">Name.</param>
/// <param name="Kind"><c>Jewellery</c>, <c>Metal</c>, <c>Stone</c> or <c>Service</c>.</param>
/// <param name="HsnCode">HSN / SAC code, or null.</param>
/// <param name="Active">Whether the category is active.</param>
/// <param name="MainCategoryId">Additive (InventoryMasters.md §1.10): its main category, or null when it is not grouped.</param>
/// <param name="MainCategoryCode">Code of the main category.</param>
/// <param name="MainCategoryName">Name of the main category.</param>
/// <param name="MainCategorySortOrder">Display order of the main category.</param>
public sealed record InventoryCategoryRecordV1(
    Guid Id, string Code, string Name, string Kind, string? HsnCode, bool Active, Guid? MainCategoryId = null, string? MainCategoryCode = null, string? MainCategoryName = null,
    int? MainCategorySortOrder = null);

/// <summary>C12b: a stock location (kind <c>Locations</c>).</summary>
/// <param name="Id">Location.</param>
/// <param name="UnitId">Branch of the location.</param>
/// <param name="Code">Code.</param>
/// <param name="Name">Name.</param>
/// <param name="LocationType">Location type (e.g. <c>Showroom</c>, <c>Karigar</c>).</param>
/// <param name="PartyId">The karigar of a karigar location, or null.</param>
/// <param name="Active">Whether the location is active.</param>
public sealed record InventoryLocationRecordV1(Guid Id, Guid UnitId, string Code, string Name, string LocationType, Guid? PartyId, bool Active);
