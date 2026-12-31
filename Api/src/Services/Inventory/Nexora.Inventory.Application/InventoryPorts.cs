using FluentValidation;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Domain;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Organizations;
using Nexora.Inventory.Domain.Rates;

namespace Nexora.Inventory.Application;

// ---- Persistence ports -----------------------------------------------------------------------------------------------

public interface IInventoryOrganizationRepository
{
    Task<InventoryOrganization?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(InventoryOrganization organization);

    Task InsertIfMissingAsync(InventoryOrganization organization, CancellationToken cancellationToken);

    /// <summary>The company and every unit below it (path prefix), for the unit pickers.</summary>
    Task<IReadOnlyList<InventoryOrganization>> ListSubtreeAsync(InventoryOrganization company, CancellationToken cancellationToken);
}

/// <summary>Metals, purities, categories and designs of a company (company-level; every read filters by the company).</summary>
public interface IMasterRepository
{
    Task<IReadOnlyList<Metal>> ListMetalsAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<Metal?> GetMetalAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    void Add(Metal metal);

    Task<IReadOnlyList<Purity>> ListPuritiesAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<Purity?> GetPurityAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    void Add(Purity purity);

    Task<IReadOnlyList<MainCategory>> ListMainCategoriesAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<MainCategory?> GetMainCategoryAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    void Add(MainCategory category);

    Task<IReadOnlyList<ItemCategory>> ListCategoriesAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<ItemCategory?> GetCategoryAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    void Add(ItemCategory category);

    Task<IReadOnlyList<Design>> ListDesignsAsync(Guid organizationId, string? search, bool activeOnly, int limit, CancellationToken cancellationToken);

    Task<Design?> GetDesignAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>Codes of the given designs of the company (labels, piece lists).</summary>
    Task<IReadOnlyDictionary<Guid, string>> DesignCodesAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<bool> DesignCodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken);

    Task<bool> ActiveDesignsUseCategoryAsync(Guid categoryId, CancellationToken cancellationToken);

    void Add(Design design);

    /// <summary>Next design sequence value (row lock inside the caller's transaction; gaps harmless).</summary>
    Task<long> NextDesignValueAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Whether any board rate uses the purity (its percentage is then fixed).</summary>
    Task<bool> PurityHasRatesAsync(Guid purityId, CancellationToken cancellationToken);

    void ExpectVersion(object entity, uint rowVersion);

    /// <summary>A transaction around several saves (the basis swap: the partial unique index is checked per row).</summary>
    Task<IInventoryTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Writes the pending changes inside the open transaction without committing it or releasing events: the outbox
    /// <see cref="Nexora.BuildingBlocks.Application.Abstractions.IUnitOfWork.SaveChangesAsync"/> commits the open transaction,
    /// so a use case calls it once, last.
    /// </summary>
    Task FlushAsync(CancellationToken cancellationToken);
}

/// <summary>A database transaction of a use case; disposing without <see cref="CommitAsync"/> rolls it back.</summary>
public interface IInventoryTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Warehouses and locations (branch-scoped: the data-scope filter applies to every read).</summary>
public interface ILocationRepository
{
    Task<IReadOnlyList<Warehouse>> ListWarehousesAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<Warehouse?> GetWarehouseAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<bool> WarehouseCodeExistsAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken);

    void Add(Warehouse warehouse);

    Task<IReadOnlyList<Location>> ListLocationsAsync(Guid organizationId, Guid? warehouseId, CancellationToken cancellationToken);

    Task<Location?> GetLocationAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    void Add(Location location);

    void ExpectVersion(object entity, uint rowVersion);
}

/// <summary>Board rates and rate locks (append-only).</summary>
public interface IRateRepository
{
    void Add(BoardRate rate);

    void Add(RateLock rateLock);

    /// <summary>Active rows of a company and business date, oldest first.</summary>
    Task<IReadOnlyList<BoardRate>> ListActiveForDayAsync(Guid organizationId, DateOnly rateDate, CancellationToken cancellationToken);

    /// <summary>Purities of a metal with a Manual row (pending or active) on the date: later basis entries do not derive them that day.</summary>
    Task<IReadOnlySet<Guid>> ManualPuritiesForDayAsync(Guid organizationId, Guid metalId, DateOnly rateDate, CancellationToken cancellationToken);

    Task<IReadOnlyList<BoardRate>> ListEntryAsync(Guid entryId, CancellationToken cancellationToken);

    Task<IReadOnlyList<BoardRate>> HistoryAsync(Guid organizationId, Guid? metalId, Guid? purityId, DateOnly from, DateOnly to, int limit, CancellationToken cancellationToken);

    Task<RateLock?> FindLockAsync(string ownerType, Guid ownerId, Guid purityId, CancellationToken cancellationToken);

    Task<RateLock?> GetLockAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<BoardRate?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);
}

// ---- Other services ------------------------------------------------------------------------------------------------

/// <summary>Reads an organisation unit from User Administration (gRPC <c>OrganizationService</c>, service token).</summary>
public interface IOrganizationDirectory
{
    Task<OrganizationSnapshot?> FindAsync(Guid organizationId, CancellationToken cancellationToken);
}

public sealed record TaxCodeFacts(Guid Id, string Code, string Kind, bool Active);

public sealed record HsnFacts(string Code, string Kind, bool Active);

public sealed record TaxCatalogFacts(IReadOnlyList<TaxCodeFacts> Codes, IReadOnlyList<HsnFacts> HsnCodes);

/// <summary>The company's tax codes and HSN / SAC codes (Accounting Configuration <c>TaxService.GetCodes</c>, service token).</summary>
public interface ITaxCatalog
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<TaxCatalogFacts> GetAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Drops the company's cached catalogue (a tax or HSN / SAC code changed – G3-C3 R-C3-b).</summary>
    void Invalidate(Guid organizationId);
}

public sealed record PartyFacts(Guid Id, bool Found, string Name, string PartyType, string? SupplierType, bool Active);

/// <summary>A party of the company (Party <c>PartyLookup.Get</c>, service token).</summary>
public interface IPartyFacts
{
    Task<PartyFacts> GetAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken);
}

/// <summary>Settings of a company (Configuration service; organisation → global → default).</summary>
public sealed record InventorySettings(string DesignFormat, decimal RateRounding, bool RateApprovalRequired, TimeZoneInfo TimeZone)
{
    /// <summary>The company's business date of an instant (BoardRates.md §1.1).</summary>
    public DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, TimeZone).DateTime);
}

public interface IInventorySettings
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The settings could not be read.</exception>
    Task<InventorySettings> GetAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>
/// Active rates of a company and day in Redis (BoardRates.md §1.2); never the system of record. Redis failures are logged
/// and never thrown: a read answers null (the caller reads the database), a write or removal is skipped.
/// </summary>
public interface IRateCache
{
    Task<IReadOnlyList<CachedRate>?> GetAsync(Guid organizationId, DateOnly rateDate, CancellationToken cancellationToken);

    Task SetAsync(Guid organizationId, DateOnly rateDate, IReadOnlyList<CachedRate> rates, CancellationToken cancellationToken);

    Task RemoveAsync(Guid organizationId, DateOnly rateDate, CancellationToken cancellationToken);
}

public sealed record CachedRate(Guid Id, Guid MetalId, Guid PurityId, decimal RatePerGram, DateTimeOffset EffectiveAt, string Source);

/// <summary>The inventory template (data file <c>Inventory/inventory-template-in.json</c>).</summary>
public interface IInventoryTemplateSource
{
    Task<InventoryTemplate> GetAsync(CancellationToken cancellationToken);
}

public sealed record InventoryTemplate(IReadOnlyList<TemplateMetal> Metals, IReadOnlyList<TemplateMainCategory> MainCategories, IReadOnlyList<TemplateCategory> Categories);

public sealed record TemplateMainCategory(string Code, string Name, int SortOrder);

public sealed record TemplateMetal(string Code, string Name, IReadOnlyList<TemplatePurity> Purities);

public sealed record TemplatePurity(string Code, string Name, decimal PurityPercent, bool IsRateBasis, string RateMode, int SortOrder);

public sealed record TemplateCategory(
    string Code, string Name, string Kind, string? MetalCode, string? PurityCode, string MakingBasis, decimal MakingValue, decimal WastagePercent,
    decimal HallmarkCharge, bool HuidRequired, string? HsnCode, int SortOrder, string? MainCategoryCode);

// ---- Shared helpers ------------------------------------------------------------------------------------------------

/// <summary>Input errors as 400 with the documented codes (domain rules raised while applying input).</summary>
public static class InventoryValidation
{
    public static ValidationException Invalid(string code, string property, string message) =>
        new([new ValidationFailure(property, message) { ErrorCode = code }]);

    public static ValidationException From(DomainException exception, string property)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Invalid(exception.Code, property, exception.Message);
    }
}

/// <summary>Audit entries of the Inventory configuration (category <c>Configuration</c>).</summary>
public static class InventoryAudit
{
    public static AuditEntry Entry(string action, string summary, string entityType, Guid id, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current) => new()
    {
        Category = AuditCategories.Configuration,
        Action = action,
        Summary = summary,
        EntityType = entityType,
        EntityId = id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };
}

/// <summary>Invariant formatting for audit values and gRPC strings.</summary>
public static class InventoryFormat
{
    public static string Number(decimal value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
}
