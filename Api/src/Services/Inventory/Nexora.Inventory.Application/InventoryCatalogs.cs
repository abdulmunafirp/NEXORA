using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.Inventory.Application;

/// <summary>Permission keys of the Inventory service (InventoryMasters.md §1.7, BoardRates.md §1.3; plan §9.2).</summary>
public static class InventoryPermissions
{
    public const string MasterView = "inventory.master.view";
    public const string MasterConfigure = "inventory.master.configure";
    public const string RateView = "inventory.rate.view";
    public const string RateConfigure = "inventory.rate.configure";
    public const string RateApprove = "inventory.rate.approve";
    public const string RateLock = "inventory.rate.lock";
    public const string StockView = "inventory.stock.view";
    public const string StockExport = "inventory.stock.export";
    public const string ReceiptCreate = "inventory.receipt.create";
    public const string TagCreate = "inventory.tag.create";
    public const string TagPrint = "inventory.tag.print";
    public const string TransferCreate = "inventory.transfer.create";
    public const string TransferReceive = "inventory.transfer.receive";
    public const string AdjustmentCreate = "inventory.adjustment.create";
    public const string AdjustmentPost = "inventory.adjustment.post";
    public const string AdjustmentApprove = "inventory.adjustment.approve";
    public const string MeltCreate = "inventory.melt.create";
    public const string MeltPost = "inventory.melt.post";
    public const string MeltApprove = "inventory.melt.approve";
    public const string CountManage = "inventory.count.manage";
    public const string CostView = "inventory.cost.view";
    public const string StockReserve = "inventory.stock.reserve";

    /// <summary>C11b (E-C11-6, O26): service-only – the Reporting reconciliation reads source events and stock value totals.</summary>
    public const string AccountingReconcile = "inventory.accounting.reconcile";

    /// <summary>C12b (E-C12-4, R4): service-only – the Reporting projections read stock movements, board rates and the inventory reference.</summary>
    public const string ReportingFeed = "inventory.reporting.feed";

    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(MasterView, "View metals, purities, item categories, designs, warehouses and locations."),
        new(MasterConfigure, "Maintain metals, purities, item categories, designs, warehouses and locations; apply the inventory template."),
        new(RateView, "View board rates, their history and rate locks."),
        new(RateConfigure, "Enter board rates."),
        new(RateApprove, "Approve board rates (used in Workflow rules for the inventory.board-rate type)."),
        new(RateLock, "Lock a board rate for a document (held by service identities; refused for user tokens)."),
        new(StockView, "View pieces, lots, the stock summary, stock documents and their history."),
        new(StockExport, "Export pieces, lots, the stock summary and stock documents."),
        new(ReceiptCreate, "Create and post opening-stock receipts."),
        new(TagCreate, "Tag untagged jewellery lots into pieces; set or correct HUIDs."),
        new(TagPrint, "Print tag labels (barcode) of pieces."),
        new(TransferCreate, "Create and dispatch stock transfers."),
        new(TransferReceive, "Receive stock transfers dispatched to the branch."),
        new(AdjustmentCreate, "Create stock adjustments (drafts)."),
        new(AdjustmentPost, "Submit stock adjustments for approval and posting."),
        new(AdjustmentApprove, "Approve stock adjustments (used in Workflow rules for the inventory.adjustment type)."),
        new(MeltCreate, "Create melting documents (drafts)."),
        new(MeltPost, "Submit melting documents for approval and posting."),
        new(MeltApprove, "Approve melting documents (used in Workflow rules for the inventory.melt type)."),
        new(CountManage, "Open, scan and close stock counts."),
        new(CostView, "See cost and value of stock (lists, details, exports, previews)."),
        new(StockReserve, "Reserve and release pieces for documents of other services (held by service identities; refused for user tokens)."),
        new(AccountingReconcile, "Read the accounting source events and stock value totals for the operational reconciliation (held by the Reporting service's identity; refused for user tokens)."),
        new(ReportingFeed, "Read stock movements, board rates and the inventory reference for the operational reports (held by the Reporting service's identity; refused for user tokens)."),
        new("platform.dead-letter.view", "View failed messages (dead letters) of the service."),
        new("platform.dead-letter.replay", "Replay a failed message (dead letter) of the service."),
    ];
}

/// <summary>Business settings of the Inventory service (InventoryMasters.md §1.7, BoardRates.md §1.3).</summary>
public static class InventorySettingCatalog
{
    public const string ServiceName = "nexora-inventory";
    public const string DesignFormatKey = "numbering.design.format";
    public const string RateRoundingKey = "inventory.rate.rounding";
    public const string RateApprovalKey = "inventory.rate.approval-required";
    public const string TimeZoneKey = "general.time-zone";

    public const string DefaultDesignFormat = "YOA-D-{SEQ:5}";
    public const decimal DefaultRateRounding = 1m;

    public const string ReceiptFormatKey = "numbering.stock-receipt.format";
    public const string TaggingFormatKey = "numbering.stock-tagging.format";
    public const string TransferFormatKey = "numbering.stock-transfer.format";
    public const string AdjustmentFormatKey = "numbering.stock-adjustment.format";
    public const string MeltFormatKey = "numbering.melt.format";
    public const string CountFormatKey = "numbering.stock-count.format";
    public const string PurchaseReturnFormatKey = "numbering.stock-purchase-return.format";
    public const string KarigarIssueFormatKey = "numbering.stock-karigar-issue.format";
    public const string KarigarReturnFormatKey = "numbering.stock-karigar-return.format";
    public const string KarigarReceiptFormatKey = "numbering.stock-karigar-receipt.format";
    public const string MetalSettlementFormatKey = "numbering.stock-metal-settlement.format";
    public const string SaleFormatKey = "numbering.stock-sale.format";
    public const string SaleReturnFormatKey = "numbering.stock-sale-return.format";
    public const string OldGoldReceiptFormatKey = "numbering.stock-old-gold.format";
    public const string CustomerMetalIssueFormatKey = "numbering.stock-customer-metal.format";
    public const string TagFormatKey = "numbering.tag.format";
    public const string LotFormatKey = "numbering.lot.format";
    public const string ReservationMinutesKey = "inventory.reservation.minutes";
    public const string MeltToleranceKey = "inventory.melt.gain-tolerance-grams";

    public const string DefaultTagFormat = "{BRANCH}{SEQ:6}";
    public const string DefaultLotFormat = "L{BRANCH}{SEQ:6}";
    public const int DefaultReservationMinutes = 30;
    public const decimal DefaultMeltTolerance = 0.010m;

    /// <summary>The number format key and default of each stock document type (StockManagement.md §1.5).</summary>
    public static IReadOnlyDictionary<string, (string Key, string Default)> DocumentFormats { get; } = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["Receipt"] = (ReceiptFormatKey, "SR/{FY:yy-yy}/{SEQ:4}"),
        ["Tagging"] = (TaggingFormatKey, "TG/{FY:yy-yy}/{SEQ:4}"),
        ["Transfer"] = (TransferFormatKey, "ST/{FY:yy-yy}/{SEQ:4}"),
        ["Adjustment"] = (AdjustmentFormatKey, "SA/{FY:yy-yy}/{SEQ:4}"),
        ["Melt"] = (MeltFormatKey, "ML/{FY:yy-yy}/{SEQ:4}"),
        ["Count"] = (CountFormatKey, "SC/{FY:yy-yy}/{SEQ:4}"),
        ["PurchaseReturn"] = (PurchaseReturnFormatKey, "PRS/{FY:yy-yy}/{SEQ:4}"),
        ["KarigarIssue"] = (KarigarIssueFormatKey, "KIS/{FY:yy-yy}/{SEQ:4}"),
        ["KarigarReturn"] = (KarigarReturnFormatKey, "KRT/{FY:yy-yy}/{SEQ:4}"),
        ["KarigarReceipt"] = (KarigarReceiptFormatKey, "KRC/{FY:yy-yy}/{SEQ:4}"),
        ["MetalSettlement"] = (MetalSettlementFormatKey, "MST/{FY:yy-yy}/{SEQ:4}"),
        ["Sale"] = (SaleFormatKey, "SL/{FY:yy-yy}/{SEQ:4}"),
        ["SaleReturn"] = (SaleReturnFormatKey, "SRN/{FY:yy-yy}/{SEQ:4}"),
        ["OldGoldReceipt"] = (OldGoldReceiptFormatKey, "OGS/{FY:yy-yy}/{SEQ:4}"),
        ["CustomerMetalIssue"] = (CustomerMetalIssueFormatKey, "CMI/{FY:yy-yy}/{SEQ:4}"),
    };

    public static IReadOnlyList<SettingDeclaration> Definitions { get; } =
    [
        new(DesignFormatKey, "NumberingFormat", "\"YOA-D-{SEQ:5}\"", null, true, true,
            "Format of generated design codes. Tokens: {YYYY} {MM} and exactly one {SEQ:n}; the result must be a valid code (letters, digits, '.', '-', '_')."),
        new(RateRoundingKey, "Decimal", "1", """{"min":0.0001,"max":1000}""", true, true,
            "Derived board rates are rounded to the nearest multiple of this step (1 = whole rupee, 0.01 = paise). To be confirmed by the client."),
        new(RateApprovalKey, "Boolean", "false", null, true, true,
            "Board rates wait for approval in Workflow (type inventory.board-rate) before they are used; without a matching rule they are rejected."),
        new(ReceiptFormatKey, "NumberingFormat", "\"SR/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of opening-stock receipt numbers (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(TaggingFormatKey, "NumberingFormat", "\"TG/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of tagging document numbers (gapless per financial year)."),
        new(TransferFormatKey, "NumberingFormat", "\"ST/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of stock transfer numbers (gapless per financial year)."),
        new(AdjustmentFormatKey, "NumberingFormat", "\"SA/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of stock adjustment numbers (gapless per financial year)."),
        new(MeltFormatKey, "NumberingFormat", "\"ML/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of melting document numbers (gapless per financial year)."),
        new(CountFormatKey, "NumberingFormat", "\"SC/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of stock count numbers (gapless per financial year)."),
        new(PurchaseReturnFormatKey, "NumberingFormat", "\"PRS/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of the numbers of stock returned to suppliers with a purchase return (gapless per financial year)."),
        new(KarigarIssueFormatKey, "NumberingFormat", "\"KIS/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of the numbers of metal sent to karigars with a metal issue (gapless per financial year)."),
        new(KarigarReturnFormatKey, "NumberingFormat", "\"KRT/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of the numbers of metal returned by karigars (gapless per financial year)."),
        new(KarigarReceiptFormatKey, "NumberingFormat", "\"KRC/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of the numbers of finished pieces received from karigars (gapless per financial year)."),
        new(MetalSettlementFormatKey, "NumberingFormat", "\"MST/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of the numbers of metal given to karigars to settle owed metal with a fine-gold settlement (gapless per financial year)."),
        new(SaleFormatKey, "NumberingFormat", "\"SL/{FY:yy-yy}/{SEQ:4}\"", null, true, true, "Format of the numbers of pieces issued for posted sales invoices (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(SaleReturnFormatKey, "NumberingFormat", "\"SRN/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of the numbers of pieces taken back for posted sales returns / credit notes (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(OldGoldReceiptFormatKey, "NumberingFormat", "\"OGS/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of the numbers of old gold received into stock for posted old-gold receipts of Sales (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(CustomerMetalIssueFormatKey, "NumberingFormat", "\"CMI/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of the numbers of gold given back to customers for posted old-gold balance returns of Sales (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(TagFormatKey, "NumberingFormat", "\"{BRANCH}{SEQ:6}\"", null, true, true,
            "Format of tag numbers (also the barcode); {BRANCH} is the branch code, one sequence per branch. The result must be 1-30 letters, digits or '-'."),
        new(LotFormatKey, "NumberingFormat", "\"L{BRANCH}{SEQ:6}\"", null, true, true,
            "Format of lot numbers; {BRANCH} is the branch code, one sequence per branch. The result must be 1-30 letters, digits or '-'."),
        new(ReservationMinutesKey, "Integer", "30", """{"min":1,"max":1440}""", true, true,
            "Minutes a piece stays reserved by a counter invoice draft before the reservation expires (orders reserve without expiry)."),
        new(MeltToleranceKey, "Decimal", "0.010", """{"min":0,"max":1}""", true, true,
            "Grams of fine weight a melt may gain over its inputs (assay tolerance); a larger gain is refused. Gains within it are not valued."),
    ];
}

/// <summary>The Workflow transaction types of Inventory (configured in <c>Workflow:TransactionTypes</c>).</summary>
public static class InventoryApprovalTypes
{
    public const string BoardRate = "inventory.board-rate";
    public const string Adjustment = "inventory.adjustment";
    public const string Melt = "inventory.melt";

    public static bool IsBoardRate(string transactionType) => transactionType == BoardRate;

    public static bool IsStockType(string transactionType) => transactionType is Adjustment or Melt;
}
