using FluentValidation;
using FluentValidation.Results;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Tax;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Application.Tax;

/// <summary>Error codes of the tax configuration (TaxConfiguration.md; Phase4_C2_Task_Plan.md §2, T6).</summary>
public static class TaxErrors
{
    // 400 – input rules
    public const string GstinInvalid = "tax.gstin_invalid";
    public const string StateInactive = "tax.state_inactive";
    public const string UnitInvalid = "tax.unit_invalid";
    public const string HsnKindMismatch = "tax.hsn_kind_mismatch";
    public const string RateBackdated = "tax.rate_backdated";
    public const string TaxCodeInactive = "tax.code_inactive";

    // 409 – conflicts
    public const string RegistrationOverlap = "tax.registration_overlap";
    public const string GstinDuplicate = "tax.gstin_duplicate";
    public const string CodeDuplicate = "tax.code_duplicate";
    public const string HsnDuplicate = "tax.hsn_duplicate";
    public const string RateDuplicate = "tax.rate_duplicate";
    public const string RateInEffect = "tax.rate_in_effect";
    public const string CodeInUse = "tax.code_in_use";
    public const string HsnInUse = "tax.hsn_in_use";
    public const string ConcurrencyConflict = "tax.concurrency_conflict";

    // 422 (REST) / FailedPrecondition (gRPC) – resolution
    public const string RegistrationMissing = "tax.registration_missing";
    public const string CodeUnknown = "tax.code_unknown";
    public const string RateMissing = "tax.rate_missing";
    public const string HsnUnknown = "tax.hsn_unknown";
    public const string StateUnknown = "tax.state_unknown";

    public static ValidationException Invalid(string code, string field, string message) =>
        new([new ValidationFailure(field, message) { ErrorCode = code }]);

    /// <summary>A domain input rule answered as 400 on the named field (T6).</summary>
    public static ValidationException AsValidation(DomainException exception, string field) => Invalid(exception.Code, field, exception.Message);
}

/// <summary>Masking of sensitive values (GSTIN) in lists and audit values (Phase4_Overview.md §4.6).</summary>
public static class TaxSensitiveValues
{
    public static string? Mask(string? value) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= 4 ? new string('•', value.Length) : $"••••{value[^4..]}";
}

/// <summary>A unit of the organisation projection: enough to walk from a branch up to its company.</summary>
public sealed record TaxUnit(Guid Id, Guid? ParentId, string Code, string Name, bool IsFinancialEntity, bool Active);

/// <summary>Tax tables of Accounting Configuration (Phase4_Database_Design.md §5).</summary>
public interface ITaxRepository
{
    Task<IReadOnlyList<TaxRegistration>> ListRegistrationsAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<TaxRegistration?> GetRegistrationAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    void Add(TaxRegistration registration);

    /// <summary>Codes with their rate versions (read only).</summary>
    Task<IReadOnlyList<TaxCode>> ListCodesAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>A code with its rate versions, tracked for a change.</summary>
    Task<TaxCode?> GetCodeAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    void Add(TaxCode code);

    Task<IReadOnlyList<HsnCode>> ListHsnAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<HsnCode?> GetHsnAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    void Add(HsnCode hsn);

    /// <summary>The usage row of an item category (InventoryMasters.md §1.6), tracked; null when none was recorded yet.</summary>
    Task<TaxCodeUsage?> GetUsageAsync(Guid categoryId, CancellationToken cancellationToken);

    void Add(TaxCodeUsage usage);

    /// <summary>Whether an active item category of the company uses the tax code.</summary>
    Task<bool> IsTaxCodeUsedByCategoryAsync(Guid organizationId, Guid taxCodeId, CancellationToken cancellationToken);

    /// <summary>Whether an active item category of the company uses the HSN / SAC code.</summary>
    Task<bool> IsHsnUsedByCategoryAsync(Guid organizationId, string hsnCode, CancellationToken cancellationToken);

    /// <summary>The tax regions of a country (global).</summary>
    Task<IReadOnlyList<TaxRegion>> ListRegionsAsync(string countryCode, CancellationToken cancellationToken);

    /// <summary>Units of the projection by id (missing ids are left out).</summary>
    Task<IReadOnlyList<TaxUnit>> GetUnitsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Every unit of the projection (a few hundred rows at most): the screens pick a company or branch from them.</summary>
    Task<IReadOnlyList<TaxUnit>> ListUnitsAsync(CancellationToken cancellationToken);

    /// <summary>The optimistic-concurrency check of an edit (row version as sent by the client).</summary>
    void ExpectVersion(object entity, uint rowVersion);

    /// <summary>
    /// Opens the transaction of a rate-version change and hands the company's business date to the database guard
    /// (<c>nexora.business_date</c>), so the trigger and the application agree on "in effect" (R-C2-a, Phase4_C3_Task_Plan.md V12).
    /// </summary>
    Task<ITaxRateTransaction> BeginRateChangeAsync(DateOnly businessDate, CancellationToken cancellationToken);
}

/// <summary>Transaction of a rate-version change: commit after <c>IUnitOfWork.SaveChangesAsync</c>.</summary>
public interface ITaxRateTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Tax settings of a company from the Configuration service (resolved per request, like <c>IChartSettings</c>).</summary>
public interface ITaxSettings
{
    /// <summary>
    /// The company's local date (Configuration setting <c>general.time-zone</c>, default UTC) – the date that decides whether a
    /// rate version is in effect (T1).
    /// </summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The Configuration service could not answer.</exception>
    Task<DateOnly> TodayAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary><c>tax.rounding.level</c> (<see cref="TaxRoundingLevels"/>), default <c>Document</c>.</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The Configuration service could not answer.</exception>
    Task<string> RoundingLevelAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>
/// Redis cache of a company's tax configuration (T3): read by Resolve, removed after every committed tax change. A cache
/// failure is never an error: the caller reads the database.
/// </summary>
public interface ITaxCache
{
    Task<TaxConfigurationSnapshot?> GetAsync(Guid organizationId, CancellationToken cancellationToken);

    Task SetAsync(Guid organizationId, TaxConfigurationSnapshot snapshot, CancellationToken cancellationToken);

    Task RemoveAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>The GST template data file (<c>Tax:TemplateFiles</c>).</summary>
public interface ITaxTemplateSource
{
    /// <exception cref="InvalidOperationException">No template file could be read.</exception>
    Task<TaxTemplate> GetAsync(CancellationToken cancellationToken);
}

public sealed record TaxTemplate(IReadOnlyList<TaxTemplateCode> Codes, IReadOnlyList<TaxTemplateHsn> HsnCodes);

public sealed record TaxTemplateCode(string Code, string Name, string Kind, string Treatment, DateOnly EffectiveFrom, decimal RatePercent, decimal? CessPercent);

public sealed record TaxTemplateHsn(string Code, string Kind, string Description, string TaxCode);

// ---- Cached configuration ------------------------------------------------------------------------------------------------

public sealed record TaxRateSnapshot(Guid Id, DateOnly EffectiveFrom, decimal RatePercent, decimal? CessPercent);

public sealed record TaxCodeSnapshot(Guid Id, string Code, string Name, string Kind, string Treatment, bool Active, IReadOnlyList<TaxRateSnapshot> Rates)
{
    public TaxRateSnapshot? RateOn(DateOnly date) => Rates.Where(r => r.EffectiveFrom <= date).MaxBy(r => r.EffectiveFrom);
}

public sealed record HsnSnapshot(Guid Id, string Code, string Kind, string Description, Guid DefaultTaxCodeId, bool Active);

public sealed record TaxRegistrationSnapshot(
    Guid Id, Guid UnitId, string Gstin, string StateCode, string StateName, string IntraStateComponent, string RegistrationType,
    string LegalName, string? TradeName, DateOnly EffectiveFrom, DateOnly? EffectiveTo, bool Active)
{
    public bool InForceOn(DateOnly date) => Active && EffectiveFrom <= date && (EffectiveTo is null || EffectiveTo >= date);
}

/// <summary>A company's tax codes, HSN / SAC codes and registrations as Resolve reads them (cached as one Redis value).</summary>
public sealed record TaxConfigurationSnapshot(IReadOnlyList<TaxCodeSnapshot> Codes, IReadOnlyList<HsnSnapshot> HsnCodes, IReadOnlyList<TaxRegistrationSnapshot> Registrations);

/// <summary>
/// Reads a company's tax configuration from the cache, or from the database (and fills the cache). Every tax command calls
/// <see cref="InvalidateAsync"/> after its commit.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class TaxConfigurationReader(ITaxRepository repository, ITaxCache cache)
{
    public async Task<TaxConfigurationSnapshot> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (await cache.GetAsync(organizationId, cancellationToken) is { } cached)
        {
            return cached;
        }

        var snapshot = await LoadAsync(organizationId, cancellationToken);
        await cache.SetAsync(organizationId, snapshot, cancellationToken);
        return snapshot;
    }

    public Task InvalidateAsync(Guid organizationId, CancellationToken cancellationToken) => cache.RemoveAsync(organizationId, cancellationToken);

    private async Task<TaxConfigurationSnapshot> LoadAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var codes = await repository.ListCodesAsync(organizationId, cancellationToken);
        var hsn = await repository.ListHsnAsync(organizationId, cancellationToken);
        var registrations = await repository.ListRegistrationsAsync(organizationId, cancellationToken);
        var regions = (await repository.ListRegionsAsync(ListTaxRegions.DefaultCountry, cancellationToken)).ToDictionary(r => r.Id);
        return new TaxConfigurationSnapshot(
            codes.Select(c => new TaxCodeSnapshot(c.Id, c.Code, c.Name, c.Kind, c.Treatment, c.Active,
                c.Rates.OrderBy(r => r.EffectiveFrom).Select(r => new TaxRateSnapshot(r.Id, r.EffectiveFrom, r.RatePercent, r.CessPercent)).ToList())).ToList(),
            hsn.Select(h => new HsnSnapshot(h.Id, h.Code, h.Kind, h.Description, h.DefaultTaxCodeId, h.Active)).ToList(),
            registrations.Select(r =>
            {
                var region = regions.GetValueOrDefault(r.RegionId);
                return new TaxRegistrationSnapshot(r.Id, r.UnitId, r.Gstin, region?.Code ?? string.Empty, region?.Name ?? string.Empty,
                    region?.IntraStateComponent ?? IntraStateComponents.Sgst, r.RegistrationType, r.LegalName, r.TradeName, r.EffectiveFrom, r.EffectiveTo, r.Active);
            }).ToList());
    }
}

/// <summary>
/// The unit chain of a company (T4): from a unit up its <c>ParentId</c> links to the company. A unit the projection does not
/// know is read from User Administration for user callers (existing on-demand read); a service caller gets null.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class TaxUnitChain(ITaxRepository repository, AccountingOrganizationResolver resolver, ICurrentUser currentUser)
{
    private const int MaxDepth = 20;

    /// <returns>The units from <paramref name="unitId"/> up to and including the company, or null when the unit is not the company or below it.</returns>
    public async Task<IReadOnlyList<TaxUnit>?> ChainAsync(Guid companyId, Guid unitId, CancellationToken cancellationToken)
    {
        var chain = new List<TaxUnit>();
        Guid? current = unitId;
        while (current is { } id && chain.Count < MaxDepth)
        {
            var unit = (await repository.GetUnitsAsync([id], cancellationToken)).FirstOrDefault() ?? await ReadOnDemandAsync(id, cancellationToken);
            if (unit is null)
            {
                return null;
            }

            chain.Add(unit);
            if (unit.Id == companyId)
            {
                return chain;
            }

            current = unit.ParentId;
        }

        return null;
    }

    private async Task<TaxUnit?> ReadOnDemandAsync(Guid id, CancellationToken cancellationToken)
    {
        if (currentUser.ClientId is not null)
        {
            return null;
        }

        var organization = await resolver.FindAsync(id, cancellationToken);
        return organization is null ? null : new TaxUnit(organization.Id, organization.ParentId, organization.Code, organization.Name, organization.IsFinancialEntity, organization.Active);
    }
}

/// <summary>Audit records of the tax configuration (category <c>Configuration</c>; GSTINs masked).</summary>
public static class TaxAudit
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

    public static Dictionary<string, object?> Snapshot(TaxRegistration r) => new()
    {
        ["unitId"] = r.UnitId,
        ["gstin"] = TaxSensitiveValues.Mask(r.Gstin),
        ["registrationType"] = r.RegistrationType,
        ["legalName"] = r.LegalName,
        ["tradeName"] = r.TradeName,
        ["effectiveFrom"] = r.EffectiveFrom.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        ["effectiveTo"] = r.EffectiveTo?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        ["active"] = r.Active,
    };

    public static Dictionary<string, object?> Snapshot(TaxCode c) => new()
    {
        ["code"] = c.Code,
        ["name"] = c.Name,
        ["kind"] = c.Kind,
        ["treatment"] = c.Treatment,
        ["active"] = c.Active,
    };

    public static Dictionary<string, object?> Snapshot(TaxRateVersion r) => new()
    {
        ["effectiveFrom"] = r.EffectiveFrom.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        ["ratePercent"] = r.RatePercent,
        ["cessPercent"] = r.CessPercent,
    };

    public static Dictionary<string, object?> Snapshot(HsnCode h) => new()
    {
        ["code"] = h.Code,
        ["kind"] = h.Kind,
        ["description"] = h.Description,
        ["defaultTaxCodeId"] = h.DefaultTaxCodeId,
        ["active"] = h.Active,
    };
}
