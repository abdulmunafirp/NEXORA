using FluentValidation;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Payments;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Application;

// ---- Persistence ports -----------------------------------------------------------------------------------------------

public interface IPurchasingOrganizationRepository
{
    Task<PurchasingOrganization?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(PurchasingOrganization organization);

    Task InsertIfMissingAsync(PurchasingOrganization organization, CancellationToken cancellationToken);

    /// <summary>The company and every unit below it (path prefix), for the branch pickers.</summary>
    Task<IReadOnlyList<PurchasingOrganization>> ListSubtreeAsync(PurchasingOrganization company, CancellationToken cancellationToken);
}

/// <summary>Filter of the bill list (shared list conventions).</summary>
public sealed record BillListFilter(
    string? Search, string? Status, Guid? UnitId, Guid? PartyId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending, int Page, int PageSize);

/// <summary>Supplier bills (branch-scoped: the data-scope filter applies to every read of a request).</summary>
public interface IBillRepository
{
    void Add(PurchaseBill bill);

    void Add(PurchaseAccountingEvent accountingEvent);

    /// <summary>The bill with its lines (tracked).</summary>
    Task<PurchaseBill?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The bill with its lines, without the data scope (consumers acting for the system).</summary>
    Task<PurchaseBill?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Row lock on the bill inside the open transaction (posting and answers of other services).</summary>
    Task LockAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<PurchaseBill> Items, int Total)> ListAsync(Guid organizationId, BillListFilter filter, int? limit, CancellationToken cancellationToken);

    /// <summary>Another live bill (not Cancelled / Rejected) of the supplier in the financial year with the same key.</summary>
    Task<bool> SupplierBillNoExistsAsync(Guid organizationId, Guid partyId, Guid yearId, string key, Guid exceptId, CancellationToken cancellationToken);

    Task<PurchaseAccountingEvent?> GetAccountingEventAsync(Guid eventId, CancellationToken cancellationToken);

    void ExpectVersion(PurchaseBill bill, uint rowVersion);

    Task<IPurchasingTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    /// <summary>Writes the pending changes inside the open transaction without committing it or releasing events (F-C3-1).</summary>
    Task FlushAsync(CancellationToken cancellationToken);

    /// <summary>Forgets every tracked change (a failed posting before the bill is rejected).</summary>
    void ClearChanges();
}

/// <summary>Gapless document numbers per company (or branch) + financial year and document type (§14.5).</summary>
public interface IDocumentSequences
{
    /// <summary>Next value; the row lock is held until the open posting transaction ends (gapless, D11).</summary>
    Task<long> NextValueAsync(Guid organizationId, string documentType, Guid scopeUnitId, Guid yearId, CancellationToken cancellationToken);
}

/// <summary>Filter of the payment list (shared list conventions).</summary>
public sealed record PaymentListFilter(
    string? Search, string? Status, string? AccountingStatus, string? Mode, Guid? UnitId, Guid? PartyId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending,
    int Page, int PageSize);

/// <summary>Supplier payments (branch-scoped: the data-scope filter applies to every read of a request).</summary>
public interface IPaymentRepository
{
    void Add(SupplierPayment payment);

    /// <summary>The payment with its allocations (tracked).</summary>
    Task<SupplierPayment?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The payment with its allocations, without the data scope (consumers acting for the system).</summary>
    Task<SupplierPayment?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Row lock on the payment inside the open transaction (posting and answers of other services).</summary>
    Task LockAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<SupplierPayment> Items, int Total)> ListAsync(Guid organizationId, PaymentListFilter filter, int? limit, CancellationToken cancellationToken);

    /// <summary>Σ paid of the party's other Submitted / Posted cash payments of the date, in every branch (cash limit, P4-Q18).</summary>
    Task<decimal> CashPaidAsync(Guid organizationId, Guid partyId, DateOnly date, Guid exceptId, CancellationToken cancellationToken);

    /// <summary>The party's bills by our number (supplier bill no. on the allocation grid).</summary>
    Task<IReadOnlyDictionary<string, (Guid BillId, string SupplierBillNo)>> BillsByNumberAsync(
        Guid organizationId, Guid partyId, IReadOnlyCollection<string> numbers, CancellationToken cancellationToken);

    void ExpectVersion(SupplierPayment payment, uint rowVersion);

    Task<IPurchasingTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    /// <summary>Forgets every tracked change (a failed posting before the payment is rejected).</summary>
    void ClearChanges();
}

/// <summary>Filter of the purchase return list (shared list conventions).</summary>
public sealed record ReturnListFilter(
    string? Search, string? Status, string? StockStatus, Guid? UnitId, Guid? PartyId, Guid? BillId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending, int Page,
    int PageSize);

/// <summary>What the live returns (not Cancelled / Rejected) of a bill line already take (§2.1).</summary>
public sealed record ReturnedShare(decimal Gross, decimal Net, decimal Amount, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess);

/// <summary>Purchase returns (branch-scoped: the data-scope filter applies to every read of a request).</summary>
public interface IReturnRepository
{
    void Add(PurchaseReturn purchaseReturn);

    /// <summary>The return with its lines (tracked).</summary>
    Task<PurchaseReturn?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The return with its lines, without the data scope (consumers acting for the system).</summary>
    Task<PurchaseReturn?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Row lock on the return inside the open transaction (answers of other services).</summary>
    Task LockAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<PurchaseReturn> Items, int Total)> ListAsync(Guid organizationId, ReturnListFilter filter, int? limit, CancellationToken cancellationToken);

    /// <summary>Σ of the live returns of the bill per bill line, without <paramref name="exceptId"/> (every branch: the bill decides).</summary>
    Task<IReadOnlyDictionary<Guid, ReturnedShare>> ReturnedAsync(Guid billId, Guid exceptId, CancellationToken cancellationToken);

    /// <summary>The returns of a bill, newest first (no lines).</summary>
    Task<IReadOnlyList<PurchaseReturn>> ListForBillAsync(Guid billId, CancellationToken cancellationToken);

    void ExpectVersion(PurchaseReturn purchaseReturn, uint rowVersion);

    Task<IPurchasingTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    /// <summary>Forgets every tracked change (a failed posting before the return is rejected).</summary>
    void ClearChanges();
}

/// <summary>A database transaction of a use case; disposing without <see cref="CommitAsync"/> rolls it back.</summary>
public interface IPurchasingTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

// ---- Other services ------------------------------------------------------------------------------------------------

/// <summary>Reads an organisation unit from User Administration (gRPC <c>OrganizationService</c>, service token).</summary>
public interface IOrganizationDirectory
{
    Task<OrganizationSnapshot?> FindAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>A supplier as the Party service knows it (<c>PartyLookup</c>).</summary>
public sealed record SupplierFacts(
    Guid Id, bool Found, string Code, string Name, string PartyType, string? SupplierType, bool Active, string? RegistrationType, string? StateCode,
    string? Gstin, Guid? PayableAccountId, int CreditDays, IReadOnlyList<Guid> BranchUnitIds, string? Address, decimal? EarlyDiscountPercent = null,
    int EarlyDiscountDays = 0, string? DefaultPaymentMode = null);

/// <summary>Suppliers and karigars of the company (Party <c>PartyLookup.Get / Search</c>, service token).</summary>
public interface IPartyDirectory
{
    Task<SupplierFacts> GetAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SupplierFacts>> SearchAsync(Guid organizationId, string? query, Guid? unitId, int take, CancellationToken cancellationToken);
}

public sealed record CategoryFacts(
    Guid Id, string Code, string Name, string Kind, Guid? MetalId, string? MetalCode, Guid? PurityId, string? PurityCode, decimal? PurityPercent,
    string? HsnCode, Guid? TaxCodeId, bool Active, string? MakingBasis = null, decimal? MakingValue = null, decimal? WastagePercent = null, bool HuidRequired = false,
    string? MainCategoryName = null);

public sealed record PurityFacts(Guid Id, Guid MetalId, string MetalCode, string Code, string Name, decimal PurityPercent, bool IsRateBasis, bool Active);

public sealed record LocationFacts(Guid Id, string Code, string Name, string LocationType, Guid WarehouseId, string WarehouseName, Guid UnitId, bool Active);

public sealed record BoardRateFacts(Guid MetalId, string MetalCode, Guid PurityId, string PurityCode, decimal PurityPercent, decimal? RatePerGram, DateOnly? RateDate);

/// <summary>Inventory masters and board rates (gRPC <c>CategoryLookup</c>, <c>RateService</c>, service token).</summary>
public interface IInventoryCatalogue
{
    /// <summary>The company's categories (all when <paramref name="ids"/> is empty).</summary>
    Task<IReadOnlyList<CategoryFacts>> GetCategoriesAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<PurityFacts>> GetPuritiesAsync(Guid organizationId, Guid? metalId, CancellationToken cancellationToken);

    /// <summary>Locations of the company (of one branch, or the given ids; empty filters = all).</summary>
    Task<IReadOnlyList<LocationFacts>> GetLocationsAsync(Guid organizationId, Guid? unitId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Every purity with the board rate in force at <paramref name="at"/> (missing rates have no rate per gram).</summary>
    Task<IReadOnlyList<BoardRateFacts>> GetRatesAsync(Guid organizationId, DateTimeOffset at, CancellationToken cancellationToken);
}

/// <summary>An open lot as Inventory knows it (<c>StockService.GetLots</c>); weights are metal (net) weights.</summary>
public sealed record StockLotFacts(
    Guid Id, Guid UnitId, string LotNo, Guid CategoryId, decimal OpenGrossWeight, string CategoryCode = "", Guid? MetalId = null, Guid? PurityId = null, decimal PurityPercent = 0m,
    decimal OpenFineWeight = 0m, Guid? LocationId = null, string LocationType = "");

/// <summary>A tagged piece as Inventory knows it (<c>StockService.GetPieces</c>).</summary>
public sealed record StockPieceFacts(Guid Id, string TagNo, Guid UnitId, Guid CategoryId, string Status, Guid? SourceLotId, decimal GrossWeight, decimal NetWeight, string? Huid = null);

/// <summary>Stock of Inventory for purchase returns (gRPC <c>StockService</c>, service token with <c>inventory.stock.view</c>, Z12).</summary>
public interface IStockDirectory
{
    /// <summary>The given lots while they are open (closed or unknown lots are left out).</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Inventory did not answer.</exception>
    Task<IReadOnlyList<StockLotFacts>> GetOpenLotsAsync(Guid organizationId, IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken);

    /// <summary>Pieces by tag number, in any status (unknown tags are left out).</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Inventory did not answer.</exception>
    Task<IReadOnlyList<StockPieceFacts>> GetPiecesAsync(Guid organizationId, IReadOnlyCollection<string> tagNumbers, CancellationToken cancellationToken);

    /// <summary>Open lots of a metal in every branch (C7a: the karigar-issue lot picker; the caller filters branch and location).</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Inventory did not answer.</exception>
    Task<IReadOnlyList<StockLotFacts>> GetMetalLotsAsync(Guid organizationId, Guid metalId, CancellationToken cancellationToken);

    /// <summary>Pieces carrying any of the HUIDs, in any status (C7a: HUID uniqueness of a job-work receipt).</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Inventory did not answer.</exception>
    Task<IReadOnlyList<StockPieceFacts>> GetPiecesByHuidAsync(Guid organizationId, IReadOnlyCollection<string> huids, CancellationToken cancellationToken);
}

public sealed record TaxLineRequest(string LineRef, Guid? TaxCodeId, string? HsnCode, decimal TaxableAmount);

public sealed record TaxLineResult(
    string LineRef, Guid TaxCodeId, string TaxCode, Guid? RateVersionId, decimal RatePercent, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess)
{
    public decimal Tax => Cgst + Sgst + Utgst + Igst + Cess;
}

public sealed record TaxResolution(bool InterState, IReadOnlyList<TaxLineResult> Lines, IReadOnlyList<Guid> RateVersionIds);

public sealed record TaxRateFacts(DateOnly EffectiveFrom, decimal RatePercent);

public sealed record TaxCodeOption(Guid Id, string Code, string Name, string Treatment, bool Active, IReadOnlyList<TaxRateFacts> Rates)
{
    /// <summary>The rate in force on a date (null when none).</summary>
    public decimal? RateOn(DateOnly date) => Rates.Where(r => r.EffectiveFrom <= date).OrderByDescending(r => r.EffectiveFrom).Select(r => (decimal?)r.RatePercent).FirstOrDefault();
}

public sealed record HsnOption(string Code, Guid? DefaultTaxCodeId, bool Active);

public sealed record TaxCodeCatalogue(IReadOnlyList<TaxCodeOption> Codes, IReadOnlyList<HsnOption> HsnCodes);

/// <summary>Tax by Accounting Configuration (<c>TaxService.Resolve</c> / <c>GetCodes</c>, service token).</summary>
public interface ITaxResolver
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<TaxResolution> ResolveInwardAsync(Guid organizationId, Guid unitId, DateOnly date, string? supplierStateCode, string? supplierRegistrationType,
        IReadOnlyList<TaxLineRequest> lines, CancellationToken cancellationToken);

    Task<TaxCodeCatalogue> GetCodesAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>An open item of a party in the Accounting Engine (<c>OpenItems.ListForParty</c>); side <c>Dr</c> / <c>Cr</c>.</summary>
public sealed record OpenItemFacts(
    Guid Id, Guid UnitId, Guid LedgerAccountId, Guid JournalId, string JournalNumber, string Kind, string Side, string DocumentRef, DateOnly DocumentDate, DateOnly DueDate,
    decimal OriginalAmount, decimal OpenAmount);

public sealed record PartyOpenItemsFacts(bool PartyFound, IReadOnlyList<OpenItemFacts> Items, decimal OpenDebit, decimal OpenCredit);

/// <summary>An active Engine bank or cash account (<c>BankAccountLookup.List</c>); the number only masked.</summary>
public sealed record BankAccountFacts(Guid Id, string Name, string Kind, string? MaskedNumber, Guid? LedgerAccountId);

/// <summary>The Accounting Engine's party open items and bank accounts for the payment screen (Engine gRPC, service token, Z5).</summary>
public interface IPayablesDirectory
{
    /// <summary>Open items of the party in the given branches (empty = every branch); side null = both.</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The Engine did not answer.</exception>
    Task<PartyOpenItemsFacts> ListOpenItemsAsync(Guid organizationId, Guid partyId, string? side, IReadOnlyList<Guid> unitIds, CancellationToken cancellationToken);

    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The Engine did not answer.</exception>
    Task<IReadOnlyList<BankAccountFacts>> ListBankAccountsAsync(Guid organizationId, Guid? unitId, CancellationToken cancellationToken);
}

/// <summary>The financial year and period of a date (<c>PeriodService.GetPeriodForDate</c>).</summary>
public sealed record FinancialYearFacts(Guid YearId, string YearCode, DateOnly? StartDate, DateOnly? EndDate, string PeriodStatus);

public interface IFinancialYears
{
    /// <summary>Null when no financial year covers the date.</summary>
    Task<FinancialYearFacts?> ForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken);
}

/// <summary>Settings of a company (Configuration service; organisation → global → default).</summary>
public sealed record PurchasingSettings(
    string BillFormat, bool AttachmentRequired, decimal MaxRoundOff, TimeZoneInfo TimeZone, string PaymentFormat = PurchasingSettingCatalog.DefaultPaymentFormat,
    decimal CashLimit = PurchasingSettingCatalog.DefaultCashLimit, int MaxChequeDays = PurchasingSettingCatalog.DefaultMaxChequeDays, string ReturnFormat = PurchasingSettingCatalog.DefaultReturnFormat,
    string JobOrderFormat = PurchasingSettingCatalog.DefaultJobOrderFormat, string MetalIssueFormat = PurchasingSettingCatalog.DefaultMetalIssueFormat,
    string MetalReturnFormat = PurchasingSettingCatalog.DefaultMetalReturnFormat, string JobReceiptFormat = PurchasingSettingCatalog.DefaultJobReceiptFormat,
    string MetalSettlementFormat = PurchasingSettingCatalog.DefaultMetalSettlementFormat)
{
    public DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, TimeZone).DateTime);
}

public interface IPurchasingSettings
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The settings could not be read.</exception>
    Task<PurchasingSettings> GetAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Non-throwing permission check of the request's user (false without a request).</summary>
public interface IPermissionProbe
{
    Task<bool> HasAsync(string permission, CancellationToken cancellationToken);
}

// ---- Shared helpers ------------------------------------------------------------------------------------------------

/// <summary>Input errors as 400 with the documented codes.</summary>
public static class PurchasingValidation
{
    public static ValidationException Invalid(string code, string property, string message) =>
        new([new ValidationFailure(property, message) { ErrorCode = code }]);

    public static ValidationException From(DomainException exception, string property)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Invalid(exception.Code, property, exception.Message);
    }
}

/// <summary>Audit entries of Purchasing documents (category <c>Transaction</c>; entity type <c>SupplierBill</c>, <c>SupplierPayment</c>, …).</summary>
public static class PurchasingAudit
{
    public static AuditEntry Entry(
        string action, string summary, Guid id, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current, string entityType = "SupplierBill") => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = entityType,
        EntityId = id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };
}

/// <summary>Invariant formats on the wire.</summary>
public static class PurchasingFormat
{
    public static string Number(decimal value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static decimal? Decimal(string? value) =>
        decimal.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : null;

    public static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date) ? date : null;

    /// <summary>GSTIN masked as <c>••••1234</c> (Phase4_Overview.md §4.8).</summary>
    public static string? Mask(string? value) => string.IsNullOrEmpty(value) ? value : "••••" + value[^Math.Min(4, value.Length)..];
}
