using Nexora.BuildingBlocks.Domain;

namespace Nexora.Reporting.Domain.Operational;

// Phase 4 C12a operational projections (OperationalReports.md §1.2–§1.3, Phase4_Database_Design.md §26.2–§26.5). Copies of the
// records Sales and Purchasing publish (snapshot events) and serve (reporting feeds): written only by set-based SQL in the
// consumers and the operational loader, read only by the report SQL. Branch-scoped rows carry the branch as the scope unit.
// No GSTIN, PAN, mobile or KYC value is held (OP-R4). Author: admin@nexroa.com · © 2026 NEXORA.

/// <summary>The record kinds of the operational projections (feed kinds) and of the operational re-read.</summary>
public static class OperationalRecordKinds
{
    public const string SalesDocuments = "SalesDocuments";
    public const string SalesOrders = "SalesOrders";
    public const string PurchaseDocuments = "PurchaseDocuments";

    /// <summary>C12b: karigar metal ledger entries (Purchasing), one feed record per document.</summary>
    public const string KarigarEntries = "KarigarEntries";

    /// <summary>C12b: stock movements (Inventory), one feed record per stock document.</summary>
    public const string StockMovements = "StockMovements";

    /// <summary>C12b: active board rates (Inventory).</summary>
    public const string BoardRates = "BoardRates";

    /// <summary>C12b: Inventory reference feeds (company-level names of the stock reports).</summary>
    public const string Metals = "Metals";
    public const string Purities = "Purities";
    public const string Categories = "Categories";
    public const string Locations = "Locations";

    /// <summary>C12b: re-read request for the four Inventory reference feeds (an unknown category or location, a category change).</summary>
    public const string InventoryReference = "InventoryReference";

    /// <summary>Tax-region names of the GST summary (Accounting Configuration <c>TaxService.GetRegions</c>).</summary>
    public const string TaxRegions = "TaxRegions";

    /// <summary>The Inventory reference feeds behind <see cref="InventoryReference"/>.</summary>
    public static IReadOnlyList<string> Reference { get; } = [Metals, Purities, Categories, Locations];

    /// <summary>Feed kinds read by a load or rebuild, in order.</summary>
    public static IReadOnlyList<string> Records { get; } =
        [SalesDocuments, SalesOrders, PurchaseDocuments, KarigarEntries, Metals, Purities, Categories, Locations, StockMovements, BoardRates];

    public static IReadOnlyList<string> All { get; } = [.. Records, InventoryReference, TaxRegions];

    /// <summary>The feed kinds a re-read request names (<see cref="InventoryReference"/> expands to the four reference feeds).</summary>
    public static IReadOnlyList<string> Expand(string kind) => kind == InventoryReference ? Reference : Records.Contains(kind) ? [kind] : [];
}

/// <summary>Valuation methods of stock (StockManagement.md §1.6).</summary>
public static class StockValuationMethods
{
    public const string Specific = "Specific";
    public const string Average = "Average";
}

/// <summary>Sales document types.</summary>
public static class SalesDocumentTypes
{
    public const string Invoice = "Invoice";
    public const string Return = "Return";

    public static IReadOnlyList<string> All { get; } = [Invoice, Return];
}

/// <summary>Purchase document types.</summary>
public static class PurchaseDocumentTypes
{
    public const string Bill = "Bill";
    public const string Return = "Return";

    public static IReadOnlyList<string> All { get; } = [Bill, Return];
}

/// <summary>A posted sales invoice or sales return (credit note) – amounts as posted, positive for returns too.</summary>
public sealed class ProjectedSalesDocument : IUnitScoped
{
    public const int NumberMaxLength = 40;
    public const int NameMaxLength = 200;
    public const int TenderSummaryMaxLength = 300;

    private ProjectedSalesDocument()
    {
    }

    public Guid DocumentId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid OrganizationUnitId { get; private set; }
    public string DocumentType { get; private set; } = SalesDocumentTypes.Invoice;
    public string DocumentNumber { get; private set; } = string.Empty;
    public DateOnly DocumentDate { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }
    public Guid? PartyId { get; private set; }
    public string PartyName { get; private set; } = string.Empty;
    public bool IsWalkIn { get; private set; }
    public bool B2b { get; private set; }
    public bool InterState { get; private set; }
    public string RegistrationType { get; private set; } = string.Empty;
    public string? StateCode { get; private set; }
    public string? OrderNumber { get; private set; }
    public Guid? OriginalDocumentId { get; private set; }
    public string? OriginalDocumentNumber { get; private set; }
    public decimal MetalValue { get; private set; }
    public decimal ValueAddition { get; private set; }
    public decimal Making { get; private set; }
    public decimal Discount { get; private set; }
    public decimal Stones { get; private set; }
    public decimal Hallmarking { get; private set; }
    public decimal ServiceCharges { get; private set; }
    public decimal Taxable { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Utgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cess { get; private set; }
    public decimal RoundOff { get; private set; }
    public decimal Total { get; private set; }
    public decimal GrossWeight { get; private set; }
    public decimal NetWeight { get; private set; }
    public decimal FineWeight { get; private set; }
    public int Pieces { get; private set; }
    public string? TenderSummary { get; private set; }
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}

/// <summary>A line of a projected sales document (tax split per line allocated by Sales – OP-R5).</summary>
public sealed class ProjectedSalesDocumentLine
{
    private ProjectedSalesDocumentLine()
    {
    }

    public Guid DocumentId { get; private set; }
    public int LineNo { get; private set; }
    public string LineKind { get; private set; } = string.Empty;
    public string? TagNumber { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public Guid CategoryId { get; private set; }
    public string CategoryCode { get; private set; } = string.Empty;
    public Guid? PurityId { get; private set; }
    public string? PurityCode { get; private set; }
    public string? HsnCode { get; private set; }
    public string? TaxCode { get; private set; }
    public decimal TaxRatePercent { get; private set; }
    public int Pieces { get; private set; }
    public decimal GrossWeight { get; private set; }
    public decimal StoneWeight { get; private set; }
    public decimal NetWeight { get; private set; }
    public decimal FineWeight { get; private set; }
    public decimal? RatePerGram { get; private set; }
    public decimal MetalValue { get; private set; }
    public decimal ValueAddition { get; private set; }
    public decimal Making { get; private set; }
    public decimal Stones { get; private set; }
    public decimal Hallmarking { get; private set; }
    public decimal ServiceCharge { get; private set; }
    public decimal Discount { get; private set; }
    public decimal Taxable { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Utgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cess { get; private set; }
    public decimal LineValue { get; private set; }
}

/// <summary>A tender of a projected sales document.</summary>
public sealed class ProjectedSalesDocumentTender
{
    private ProjectedSalesDocumentTender()
    {
    }

    public Guid DocumentId { get; private set; }
    public int Seq { get; private set; }
    public string Mode { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public string? BankAccountName { get; private set; }
    public string? AdvanceNumber { get; private set; }
    public DateOnly? DueDate { get; private set; }
}

/// <summary>A posted supplier bill or purchase return (debit note); tax heads are Σ of the lines.</summary>
public sealed class ProjectedPurchaseDocument : IUnitScoped
{
    private ProjectedPurchaseDocument()
    {
    }

    public Guid DocumentId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid OrganizationUnitId { get; private set; }
    public string DocumentType { get; private set; } = PurchaseDocumentTypes.Bill;
    public string DocumentNumber { get; private set; } = string.Empty;
    public string? SupplierBillNo { get; private set; }
    public DateOnly DocumentDate { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public DateTimeOffset PostedAt { get; private set; }
    public Guid PartyId { get; private set; }
    public string PartyName { get; private set; } = string.Empty;
    public bool B2b { get; private set; }
    public bool InterState { get; private set; }
    public string RegistrationType { get; private set; } = string.Empty;
    public string? StateCode { get; private set; }
    public string TaxTreatment { get; private set; } = string.Empty;
    public Guid? OriginalDocumentId { get; private set; }
    public string? OriginalDocumentNumber { get; private set; }
    public decimal Taxable { get; private set; }
    public decimal Tax { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Utgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cess { get; private set; }
    public decimal RoundOff { get; private set; }
    public decimal Total { get; private set; }
    public decimal GrossWeight { get; private set; }
    public decimal NetWeight { get; private set; }
    public decimal FineWeight { get; private set; }
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}

/// <summary>A line of a projected purchase document.</summary>
public sealed class ProjectedPurchaseDocumentLine
{
    public const int DescriptionMaxLength = 300;

    private ProjectedPurchaseDocumentLine()
    {
    }

    public Guid DocumentId { get; private set; }
    public int LineNo { get; private set; }
    public string LineKind { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public Guid CategoryId { get; private set; }
    public string CategoryCode { get; private set; } = string.Empty;
    public Guid? MetalId { get; private set; }
    public Guid? PurityId { get; private set; }
    public decimal? PurityPercent { get; private set; }
    public string? HsnCode { get; private set; }
    public string? TaxCode { get; private set; }
    public decimal? TaxRatePercent { get; private set; }
    public decimal? GrossWeight { get; private set; }
    public decimal? StoneWeight { get; private set; }
    public decimal? NetWeight { get; private set; }
    public decimal? FineWeight { get; private set; }
    public decimal Amount { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Utgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cess { get; private set; }
}

/// <summary>A sales order from confirmation on; the highest <see cref="SnapshotVersion"/> wins (OP-R2).</summary>
public sealed class ProjectedSalesOrder : IUnitScoped
{
    private ProjectedSalesOrder()
    {
    }

    public Guid OrderId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid OrganizationUnitId { get; private set; }
    public long SnapshotVersion { get; private set; }
    public string OrderNumber { get; private set; } = string.Empty;
    public string OrderType { get; private set; } = string.Empty;
    public string Status { get; private set; } = string.Empty;
    public DateOnly BookingDate { get; private set; }
    public DateOnly PromisedDate { get; private set; }
    public DateTimeOffset? ReadyAt { get; private set; }
    public Guid PartyId { get; private set; }
    public string PartyName { get; private set; } = string.Empty;
    public Guid? KarigarId { get; private set; }
    public string? KarigarName { get; private set; }
    public string? JobOrderNumber { get; private set; }
    public string? JobOrderStatus { get; private set; }
    public string RateOption { get; private set; } = string.Empty;
    public decimal? LockedNetWeight { get; private set; }
    public decimal? InvoicedWeight { get; private set; }
    public decimal EstNetWeight { get; private set; }
    public decimal EstTotal { get; private set; }
    public decimal AdvanceHeld { get; private set; }
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}

/// <summary>A line of a projected sales order.</summary>
public sealed class ProjectedSalesOrderLine
{
    private ProjectedSalesOrderLine()
    {
    }

    public Guid OrderId { get; private set; }
    public int LineNo { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public string CategoryCode { get; private set; } = string.Empty;

    /// <summary>The item category; null on a line read before the snapshot carried it.</summary>
    public Guid? CategoryId { get; private set; }

    public string? PurityCode { get; private set; }
    public decimal? EstNetWeight { get; private set; }
    public bool Invoiced { get; private set; }
}

/// <summary>A rate lock of a projected rate-fixed order (one per karat – as built: the order carries a list, not single columns).</summary>
public sealed class ProjectedSalesOrderRateLock
{
    private ProjectedSalesOrderRateLock()
    {
    }

    public Guid OrderId { get; private set; }
    public string PurityCode { get; private set; } = string.Empty;
    public decimal RatePerGram { get; private set; }
    public decimal LockedNetWeight { get; private set; }
    public decimal InvoicedWeight { get; private set; }
    public decimal TolerancePercent { get; private set; }
}

/// <summary>A GST state / union-territory name for the GST summary (re-read from Accounting Configuration with the load and each reconciliation).</summary>
public sealed class ReportingTaxRegion
{
    private ReportingTaxRegion()
    {
    }

    public Guid OrganizationId { get; private set; }
    public string StateCode { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public DateTimeOffset AppliedAt { get; private set; }
}

// ---- C12b (Phase4_Database_Design.md §26.6–§26.9) ---------------------------------------------------------------------------------

/// <summary>
/// A stock movement as Inventory posted it (immutable; one row per <c>stock_movements</c> row). On-hand and value are computed from the
/// movements at query time (R18): into <see cref="ToLocationId"/> counts +, out of <see cref="FromLocationId"/> counts −.
/// </summary>
public sealed class ProjectedStockMovement : IUnitScoped
{
    private ProjectedStockMovement()
    {
    }

    public Guid MovementId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid OrganizationUnitId { get; private set; }
    public Guid DocumentId { get; private set; }
    public string DocumentType { get; private set; } = string.Empty;
    public string DocumentNumber { get; private set; } = string.Empty;
    public int LineNo { get; private set; }
    public string MovementType { get; private set; } = string.Empty;
    public DateOnly BusinessDate { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public Guid? PieceId { get; private set; }
    public string? TagNumber { get; private set; }
    public Guid? LotId { get; private set; }
    public string? LotNumber { get; private set; }
    public Guid? MetalId { get; private set; }
    public Guid CategoryId { get; private set; }
    public Guid PurityId { get; private set; }
    public Guid? FromLocationId { get; private set; }
    public Guid? ToLocationId { get; private set; }
    public int Pieces { get; private set; }
    public decimal GrossWeight { get; private set; }
    public decimal NetWeight { get; private set; }
    public decimal FineWeight { get; private set; }
    public decimal CostValue { get; private set; }
    public string ValuationMethod { get; private set; } = StockValuationMethods.Specific;
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}

/// <summary>
/// A karigar metal ledger entry as Purchasing wrote it (immutable). Fine balance = Σ (debit − credit); owed fine is derived per branch,
/// karigar and metal as max(−balance, 0) – as built no per-entry owed-fine change is held.
/// </summary>
public sealed class ProjectedKarigarEntry : IUnitScoped
{
    private ProjectedKarigarEntry()
    {
    }

    public Guid EntryId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid OrganizationUnitId { get; private set; }
    public Guid PartyId { get; private set; }
    public Guid MetalId { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public string DocumentType { get; private set; } = string.Empty;
    public Guid DocumentId { get; private set; }
    public string DocumentNumber { get; private set; } = string.Empty;
    public decimal DebitWeight { get; private set; }
    public decimal CreditWeight { get; private set; }
    public decimal OwedValueChange { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}

/// <summary>An active board rate (company-level; a rate waiting for approval is not in force and never projected).</summary>
public sealed class ProjectedBoardRate
{
    private ProjectedBoardRate()
    {
    }

    public Guid RateId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid MetalId { get; private set; }
    public Guid PurityId { get; private set; }
    public string PurityCode { get; private set; } = string.Empty;
    public DateOnly RateDate { get; private set; }
    public DateTimeOffset EffectiveAt { get; private set; }
    public decimal RatePerGram { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string? ApprovedBy { get; private set; }
    public DateTimeOffset LastEventAt { get; private set; }
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}

/// <summary>An Inventory metal (company-level reference copy; newest wins by <see cref="LastEventAt"/>).</summary>
public sealed class InventoryMetalRef
{
    private InventoryMetalRef()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool Active { get; private set; }
    public DateTimeOffset LastEventAt { get; private set; }
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}

/// <summary>An Inventory purity of a metal (reference copy).</summary>
public sealed class InventoryPurityRef
{
    private InventoryPurityRef()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid MetalId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public decimal PurityPercent { get; private set; }
    public bool IsBasis { get; private set; }
    public int SortOrder { get; private set; }
    public bool Active { get; private set; }
    public DateTimeOffset LastEventAt { get; private set; }
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}

/// <summary>An Inventory item category (reference copy; <c>ItemCategoryChangedV1</c> updates code, kind, HSN and active – the name and the main category come with the re-read).</summary>
public sealed class InventoryCategoryRef
{
    private InventoryCategoryRef()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Kind { get; private set; } = string.Empty;
    public string? HsnCode { get; private set; }
    public bool Active { get; private set; }

    /// <summary>The main category it belongs to (null = not grouped), with its code, name and order.</summary>
    public Guid? MainCategoryId { get; private set; }

    public string? MainCategoryCode { get; private set; }
    public string? MainCategoryName { get; private set; }
    public int? MainCategorySortOrder { get; private set; }
    public DateTimeOffset LastEventAt { get; private set; }
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}

/// <summary>An Inventory stock location of a branch (reference copy; <see cref="PartyId"/> for a karigar location).</summary>
public sealed class InventoryLocationRef
{
    private InventoryLocationRef()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid UnitId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string LocationType { get; private set; } = string.Empty;
    public Guid? PartyId { get; private set; }
    public bool Active { get; private set; }
    public DateTimeOffset LastEventAt { get; private set; }
    public Guid? SeenRunId { get; private set; }
    public DateTimeOffset AppliedAt { get; private set; }
}
