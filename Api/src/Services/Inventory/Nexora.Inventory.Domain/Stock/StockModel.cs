using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Stock;

/// <summary>Types of stock documents (StockManagement.md §1.5).</summary>
public static class StockDocumentTypes
{
    public const string Receipt = "Receipt";
    public const string Tagging = "Tagging";
    public const string Transfer = "Transfer";
    public const string Adjustment = "Adjustment";
    public const string Melt = "Melt";
    public const string Count = "Count";

    /// <summary>Stock returned to the supplier of a posted supplier bill (C6b, created only from Purchasing's debit note).</summary>
    public const string PurchaseReturn = "PurchaseReturn";

    /// <summary>Metal sent to a karigar (C7a, created only from Purchasing's metal issue).</summary>
    public const string KarigarIssue = "KarigarIssue";

    /// <summary>Unused metal back from a karigar (C7a, from Purchasing's metal return).</summary>
    public const string KarigarReturn = "KarigarReturn";

    /// <summary>Finished pieces from a karigar (C7a, from Purchasing's job-work receipt).</summary>
    public const string KarigarReceipt = "KarigarReceipt";

    /// <summary>Metal lot weight given to a karigar to settle owed metal (C7b, from Purchasing's fine-gold settlement); leaves the company.</summary>
    public const string MetalSettlement = "MetalSettlement";

    /// <summary>Pieces sold on a posted sales invoice (C9a, created only from Sales' <c>SalesTaxInvoicePostedV1</c>); they leave the company.</summary>
    public const string Sale = "Sale";

    /// <summary>Pieces back from a posted sales return / credit note (C10b, created only from Sales' <c>SalesReturnPostedV1</c>); they are stock again.</summary>
    public const string SaleReturn = "SaleReturn";

    /// <summary>Old gold bought from a customer (C14a, created only from Sales' <c>OldGoldReceivedV1</c>): one metal lot per line at its value.</summary>
    public const string OldGoldReceipt = "OldGoldReceipt";

    /// <summary>Lot weight given back to a customer for an old-gold balance (C14b, created only from Sales' <c>OldGoldReturnIssuedV1</c>); it leaves the company.</summary>
    public const string CustomerMetalIssue = "CustomerMetalIssue";

    public static IReadOnlyList<string> All { get; } =
    [
        Receipt, Tagging, Transfer, Adjustment, Melt, Count, PurchaseReturn, KarigarIssue, KarigarReturn, KarigarReceipt, MetalSettlement, Sale, SaleReturn, OldGoldReceipt,
        CustomerMetalIssue,
    ];

    /// <summary>Documents created only from another service's documents (never through the stock document API).</summary>
    public static bool IsFromOtherService(string type) => IsKarigar(type) || type is MetalSettlement or Sale or SaleReturn or OldGoldReceipt or CustomerMetalIssue;

    /// <summary>Documents that move stock to, from or out of a karigar's location (the only ones that may touch karigar lots).</summary>
    public static bool IsKarigar(string type) => type is KarigarIssue or KarigarReturn or KarigarReceipt;
}

/// <summary>Statuses of stock documents (Phase4_Database_Design.md §10.2).</summary>
public static class StockDocumentStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Posted = "Posted";
    public const string Dispatched = "Dispatched";
    public const string Received = "Received";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";
    public const string Open = "Open";
    public const string Closed = "Closed";

    public static IReadOnlyList<string> All { get; } = [Draft, Submitted, Posted, Dispatched, Received, Rejected, Cancelled, Open, Closed];
}

/// <summary>Piece statuses (StockManagement.md §1.2, W17).</summary>
public static class PieceStatuses
{
    public const string InStock = "InStock";
    public const string Reserved = "Reserved";
    public const string InTransit = "InTransit";
    public const string OnApproval = "OnApproval";
    public const string WithKarigar = "WithKarigar";
    public const string Sold = "Sold";
    public const string Melted = "Melted";
    public const string WrittenOff = "WrittenOff";

    /// <summary>Returned to the supplier with a purchase return (C6b).</summary>
    public const string ReturnedToSupplier = "ReturnedToSupplier";

    public static IReadOnlyList<string> All { get; } = [InStock, Reserved, InTransit, OnApproval, WithKarigar, Sold, Melted, WrittenOff, ReturnedToSupplier];

    /// <summary>Statuses of pieces that are no longer stock.</summary>
    public static IReadOnlyList<string> Gone { get; } = [Sold, Melted, WrittenOff, ReturnedToSupplier];
}

public static class LotStatuses
{
    public const string Open = "Open";
    public const string Closed = "Closed";

    public static IReadOnlyList<string> All { get; } = [Open, Closed];
}

/// <summary>Valuation of a lot (StockManagement.md §1.3, P4-Q5).</summary>
public static class LotValuations
{
    /// <summary>Metal lots: weighted average per fine gram of the company's metal pool.</summary>
    public const string Average = "Average";

    /// <summary>Untagged jewellery lots: their own cost.</summary>
    public const string Specific = "Specific";
}

public static class LineDirections
{
    public const string In = "In";
    public const string Out = "Out";
}

/// <summary>Movement types of the stock ledger (StockManagement.md §1.4).</summary>
public static class MovementTypes
{
    public const string Receipt = "Receipt";
    public const string TagIssue = "TagIssue";
    public const string TagReceipt = "TagReceipt";
    public const string TransferOut = "TransferOut";
    public const string TransferIn = "TransferIn";
    public const string Move = "Move";
    public const string AdjustmentIn = "AdjustmentIn";
    public const string AdjustmentOut = "AdjustmentOut";
    public const string MeltIssue = "MeltIssue";
    public const string MeltReceipt = "MeltReceipt";
    public const string PurchaseReceipt = "PurchaseReceipt";
    public const string PurchaseReturn = "PurchaseReturn";
    public const string SaleIssue = "SaleIssue";
    public const string SaleReturn = "SaleReturn";
    public const string JobWorkIssue = "JobWorkIssue";
    public const string JobWorkReceipt = "JobWorkReceipt";
    public const string SettlementIssue = "SettlementIssue";

    /// <summary>Metal back from a karigar into a branch lot (C7a).</summary>
    public const string JobWorkReturn = "JobWorkReturn";

    /// <summary>Fine weight consumed from a karigar's lots by a return or a job-work receipt (C7a).</summary>
    public const string JobWorkConsume = "JobWorkConsume";

    /// <summary>Old gold received from a customer into a new metal lot (C14a).</summary>
    public const string OldGoldReceipt = "OldGoldReceipt";

    /// <summary>Lot weight given back to a customer for an old-gold balance (C14b).</summary>
    public const string CustomerMetalIssue = "CustomerMetalIssue";

    public static IReadOnlyList<string> All { get; } =
    [
        Receipt, TagIssue, TagReceipt, TransferOut, TransferIn, Move, AdjustmentIn, AdjustmentOut, MeltIssue, MeltReceipt,
        PurchaseReceipt, PurchaseReturn, SaleIssue, SaleReturn, JobWorkIssue, JobWorkReceipt, SettlementIssue, JobWorkReturn, JobWorkConsume, OldGoldReceipt,
        CustomerMetalIssue,
    ];
}

/// <summary>Accounting status of a stock document (the Engine's answer to its accounting event).</summary>
public static class StockAccountingStatuses
{
    public const string NotRequired = "NotRequired";
    public const string Pending = "Pending";
    public const string Posted = "Posted";
    public const string Failed = "Failed";
}

/// <summary>Why a reservation ended.</summary>
public static class ReleaseReasons
{
    public const string Owner = "Owner";
    public const string Expired = "Expired";
    public const string Issued = "Issued";

    /// <summary>C9b: the hold moved to another owner in the same transaction (a sales order's pieces taken over by its invoice).</summary>
    public const string TakenOver = "TakenOver";
}

/// <summary>Error codes of stock management (StockManagement.md).</summary>
public static class StockErrors
{
    public const string LineInvalid = "stock.line_invalid";
    public const string LotInvalid = "stock.lot_invalid";
    public const string LocationInvalid = "stock.location_invalid";
    public const string HuidInvalid = "stock.huid_invalid";
    public const string ReasonRequired = "stock.reason_required";
    public const string MeltInvalid = "stock.melt_invalid";
    public const string TagFormatInvalid = "stock.tag_format_invalid";
    public const string HuidDuplicate = "stock.huid_duplicate";
    public const string PieceLocked = "stock.piece_locked";
    public const string LotInsufficient = "stock.lot_insufficient";
    public const string PieceUnavailable = "stock.piece_unavailable";

    /// <summary>A sales return names a piece that is no longer sold on that invoice (C10b).</summary>
    public const string PieceNotSold = "stock.piece_not_sold";
    public const string CountOpen = "stock.count_open";
    public const string StatusInvalid = "stock.status_invalid";
    public const string LineChanged = "stock.line_changed";
    public const string PeriodNotFound = "period.not_found";

    /// <summary>State rules answered with 409 (the others are input rules, 400; <see cref="PeriodNotFound"/> is 422).</summary>
    public static IReadOnlySet<string> Conflicts { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        TagFormatInvalid, HuidDuplicate, PieceLocked, LotInsufficient, PieceUnavailable, CountOpen, StatusInvalid, LineChanged,
    };
}

/// <summary>Weight and money rules (StockManagement.md §1.1, §1.3).</summary>
public static class StockMath
{
    /// <summary>Fine weight = round(weight × purity % / 100, 3).</summary>
    public static decimal Fine(decimal weight, decimal purityPercent) => decimal.Round(weight * purityPercent / 100m, 3, MidpointRounding.AwayFromZero);

    public static decimal Money(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Weights in grams with at most 3 decimals.</summary>
    public static bool IsWeight(decimal value) => decimal.Round(value, 3) == value;

    /// <summary>
    /// Share of a specific cost for an issue of <paramref name="fineIssued"/> out of <paramref name="openFine"/>: open cost × fine ÷
    /// open fine (2 decimals); the issue that empties the lot takes the remaining cost, so no rounding remainder stays.
    /// </summary>
    public static decimal Share(decimal openCost, decimal openFine, decimal fineIssued) =>
        fineIssued >= openFine || openFine <= 0 ? openCost : Math.Min(openCost, Money(openCost * fineIssued / openFine));

    /// <summary>Value of an issue from an average pool: current average × fine issued (2 decimals), never more than the pool value.</summary>
    public static decimal PoolIssue(decimal poolValue, decimal poolFine, decimal fineIssued) =>
        poolFine <= 0 ? 0 : fineIssued >= poolFine ? poolValue : Math.Min(poolValue, Money(poolValue * fineIssued / poolFine));

    /// <summary>HUID: 6 letters / digits, stored in upper case (W8).</summary>
    public static string? Huid(string? value)
    {
        var huid = value?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(huid))
        {
            return null;
        }

        return huid.Length == 6 && huid.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            ? huid
            : throw new DomainException(StockErrors.HuidInvalid, "A HUID has exactly 6 letters or digits.");
    }

    /// <summary>A generated tag or lot number: 1–30 characters of A–Z, a–z, 0–9 and '-' (Code 128 labels, keyboard-wedge scanners).</summary>
    public static string TagNumber(string value) =>
        value.Length is > 0 and <= 30 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? value
            : throw new DomainException(StockErrors.TagFormatInvalid, $"The generated number '{value}' is not 1-30 letters, digits or '-'; correct the tag / lot number format.");
}
