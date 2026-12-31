using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.Sales.Application;

/// <summary>
/// Permission keys of the Sales service (SalesOrders.md §5, L26; plan §9.2). C8b: <c>sales.order.advance</c>; C9a: <c>sales.invoice.*</c>;
/// C9b: <c>sales.invoice.credit</c>, <c>sales.order.print</c> (M30); C10a: <c>sales.receipt.*</c> (receipts and refunds, N28); C10b: <c>sales.return.*</c>; C14a: <c>sales.oldgold.*</c>.
/// </summary>
public static class SalesPermissions
{
    public const string OrderView = "sales.order.view";
    public const string OrderCreate = "sales.order.create";
    public const string OrderEdit = "sales.order.edit";
    public const string OrderConfirm = "sales.order.confirm";
    public const string OrderCancel = "sales.order.cancel";
    public const string OrderAdvance = "sales.order.advance";
    public const string OrderExport = "sales.order.export";
    public const string OrderOverridePricing = "sales.order.override-pricing";
    public const string OrderPrint = "sales.order.print";
    public const string InvoiceView = "sales.invoice.view";
    public const string InvoiceCreate = "sales.invoice.create";
    public const string InvoicePost = "sales.invoice.post";
    public const string InvoiceExport = "sales.invoice.export";
    public const string InvoicePrint = "sales.invoice.print";
    public const string InvoiceOverrideRate = "sales.invoice.override-rate";
    public const string InvoiceDiscount = "sales.invoice.discount";
    public const string InvoiceCredit = "sales.invoice.credit";
    public const string ReceiptView = "sales.receipt.view";
    public const string ReceiptCreate = "sales.receipt.create";
    public const string ReceiptPost = "sales.receipt.post";
    public const string ReceiptExport = "sales.receipt.export";
    public const string ReceiptPrint = "sales.receipt.print";
    public const string ReceiptDiscount = "sales.receipt.discount";
    public const string ReceiptRefund = "sales.receipt.refund";
    public const string ReturnView = "sales.return.view";
    public const string ReturnCreate = "sales.return.create";
    public const string ReturnPost = "sales.return.post";
    public const string ReturnExport = "sales.return.export";
    public const string ReturnPrint = "sales.return.print";
    public const string OldGoldView = "sales.oldgold.view";
    public const string OldGoldCreate = "sales.oldgold.create";
    public const string OldGoldPost = "sales.oldgold.post";
    public const string OldGoldOverride = "sales.oldgold.override";
    public const string OldGoldReturn = "sales.oldgold.return";
    public const string OldGoldExport = "sales.oldgold.export";
    public const string OldGoldPrint = "sales.oldgold.print";

    /// <summary>C11b (E-C11-4, O26): service-only – the Reporting reconciliation reads the accounting source events and stock legs.</summary>
    public const string AccountingReconcile = "sales.accounting.reconcile";

    /// <summary>C12a (E-C12-2, R4): service-only – the Reporting projections read posted documents and orders (gRPC <c>ReportingFeed</c>).</summary>
    public const string ReportingFeed = "sales.reporting.feed";

    /// <summary>Cost of the pieces sold (Inventory's key; shown only with it, SalesInvoices.md §2.1).</summary>
    public const string CostView = "inventory.cost.view";

    /// <summary>Full GSTIN of the customer (Party's reveal key, Phase4_Overview.md §4.8).</summary>
    public const string TaxIdReveal = "parties.taxid.reveal";

    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(OrderView, "View sales orders, their lines, estimate, rate locks and design photos."),
        new(OrderCreate, "Create draft sales orders, change and cancel drafts, preview prices and add design photos to drafts."),
        new(OrderEdit, "Change the promised delivery and notes of confirmed orders, mark orders ready and add or remove design photos of confirmed orders."),
        new(OrderConfirm, "Confirm sales orders (number, rate lock of rate-fixed orders)."),
        new(OrderCancel, "Cancel confirmed sales orders (with the refund or forfeit of a booking advance)."),
        new(OrderAdvance, "Receive booking advances on confirmed sales orders (AR receipts posted to the customer's advance account)."),
        new(OrderExport, "Export sales orders."),
        new(OrderOverridePricing, "Use a making charge or wastage different from the category default on a sales order."),
        new(OrderPrint, "Print sales orders and their advance receipts."),
        new(InvoiceView, "View sales invoices, their lines, tenders, stock issue and journal."),
        new(InvoiceCreate, "Create draft sales invoices (pieces reserved while drafting), change and cancel drafts and preview prices."),
        new(InvoicePost, "Post sales invoices (number, stock issue and accounting) and retry a refused stock issue."),
        new(InvoiceExport, "Export sales invoices."),
        new(InvoicePrint, "Print GST tax invoices."),
        new(InvoiceOverrideRate, "Use a gold rate different from the board rate on a sales invoice line."),
        new(InvoiceDiscount, "Give a discount on the making charges of a sales invoice line."),
        new(InvoiceCredit, "Sell on credit to a named customer (a Credit tender, due after the customer's credit days)."),
        new(ReceiptView, "View customer receipts and refunds, their allocations and journal, and the customer's open items."),
        new(ReceiptCreate, "Create draft customer receipts, change and cancel drafts."),
        new(ReceiptPost, "Post customer receipts (number, approval and accounting)."),
        new(ReceiptExport, "Export customer receipts and refunds."),
        new(ReceiptPrint, "Print customer receipts and refund vouchers."),
        new(ReceiptDiscount, "Give a settlement discount on a customer receipt allocation."),
        new(ReceiptRefund, "Create, change, cancel and post customer refunds of open advances, on-account receipts and credit notes."),
        new(ReturnView, "View sales returns (credit notes), their lines, refunds, stock return and journal, and the returnable lines of an invoice."),
        new(ReturnCreate, "Create draft sales returns against posted invoices, change and cancel drafts."),
        new(ReturnPost, "Post sales returns (credit note number, approval, stock return and accounting) and retry a refused stock return."),
        new(ReturnExport, "Export sales returns."),
        new(ReturnPrint, "Print GST credit notes."),
        new(OldGoldView, "View old-gold receipts, their lines, lots, ledger effect and journal, and the customers' old-gold metal balances."),
        new(OldGoldCreate, "Create draft old-gold receipts, change and cancel drafts, preview their weights and values and retry a refused stock receipt."),
        new(OldGoldPost, "Post old-gold receipts (number, approval, stock lot, customer metal credit and accounting)."),
        new(OldGoldOverride, "Use a melting deduction on an old-gold line below the company's default deduction."),
        new(OldGoldReturn, "Return customers' old-gold metal balances in cash, by bank or in gold."),
        new(OldGoldExport, "Export old-gold receipts and customer metal balances."),
        new(OldGoldPrint, "Print old-gold purchase vouchers."),
        new(AccountingReconcile, "Read the accounting source events and stock legs of Sales documents for the operational reconciliation (held by the Reporting service's identity; refused for user tokens)."),
        new(ReportingFeed, "Read posted sales documents and sales orders for the operational reports (held by the Reporting service's identity; refused for user tokens)."),
        new("platform.dead-letter.view", "View failed messages (dead letters) of the service."),
        new("platform.dead-letter.replay", "Replay a failed message (dead letter) of the service."),
    ];
}

/// <summary>Business settings of the Sales service (SalesOrders.md §5).</summary>
public static class SalesSettingCatalog
{
    public const string ServiceName = "nexora-sales";
    public const string OrderFormatKey = "numbering.sales-order.format";
    public const string AdvanceFormatKey = "numbering.sales-advance.format";
    public const string SuggestedAdvanceKey = "sales.order.suggested-advance-percent";
    public const string RateLockToleranceKey = "sales.order.rate-lock-tolerance-percent";
    public const string RoundOffKey = "sales.invoice.round-off";
    public const string TimeZoneKey = "general.time-zone";
    public const string InvoiceFormatKey = "numbering.sales-invoice.format";
    public const string MaxDiscountKey = "sales.invoice.max-discount-percent";
    public const string RateOverrideToleranceKey = "sales.invoice.rate-override-tolerance-percent";
    public const string ReceiptFormatKey = "numbering.customer-receipt.format";
    public const string RefundFormatKey = "numbering.customer-refund.format";
    public const string CreditLimitActionKey = "sales.credit.limit-action";
    public const string KycThresholdKey = "sales.kyc.threshold-amount";
    public const string CashLimitKey = "sales.cash.limit-amount";
    public const string ReturnFormatKey = "numbering.sales-return.format";
    public const string ReturnMaxDaysKey = "sales.return.max-days";
    public const string OldGoldFormatKey = "numbering.old-gold.format";
    public const string OldGoldReturnFormatKey = "numbering.old-gold-return.format";
    public const string OldGoldDeductionKey = "sales.old-gold.deduction-percent";
    public const string OldGoldCashPayoutLimitKey = "sales.old-gold.cash-payout-limit";

    public const string DefaultOrderFormat = "SO/{FY:yy-yy}/{SEQ:4}";
    public const string DefaultAdvanceFormat = "AR/{FY:yy-yy}/{SEQ:4}";
    public const decimal DefaultSuggestedAdvancePercent = 25m;
    public const decimal DefaultRateLockTolerancePercent = 10m;
    public const bool DefaultRoundOff = false;
    public const string DefaultInvoiceFormat = "SI/{BRANCH}/{FY:yy-yy}/{SEQ:4}";
    public const decimal DefaultMaxDiscountPercent = 10m;
    public const decimal DefaultRateOverrideTolerancePercent = 2m;
    public const string DefaultReceiptFormat = "CR/{FY:yy-yy}/{SEQ:4}";
    public const string DefaultRefundFormat = "RF/{FY:yy-yy}/{SEQ:4}";
    public const string DefaultCreditLimitAction = CreditLimitActions.Warn;
    public const decimal DefaultKycThreshold = 200000m;
    public const decimal DefaultCashLimit = 200000m;
    public const string DefaultReturnFormat = "CN/{BRANCH}/{FY:yy-yy}/{SEQ:4}";
    public const int DefaultReturnMaxDays = 30;
    public const string DefaultOldGoldFormat = "OG/{FY:yy-yy}/{SEQ:4}";
    public const string DefaultOldGoldReturnFormat = "OGR/{FY:yy-yy}/{SEQ:4}";
    public const decimal DefaultOldGoldDeductionPercent = 0m;
    public const decimal DefaultOldGoldCashPayoutLimit = 10000m;

    public static IReadOnlyList<SettingDeclaration> Definitions { get; } =
    [
        new(OrderFormatKey, "NumberingFormat", "\"SO/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of sales order numbers, assigned when the order is confirmed (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(AdvanceFormatKey, "NumberingFormat", "\"AR/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of advance receipt numbers (AR/…), assigned when a booking advance is received (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(SuggestedAdvanceKey, "Decimal", "25", """{"min":0,"max":100}""", true, true,
            "Booking advance suggested on a new order, as a percentage of the estimated total."),
        new(RateLockToleranceKey, "Decimal", "10", """{"min":0,"max":100}""", true, true,
            "Net weight a rate-fixed order locks above its estimated net weight, in percent; more delivered weight is invoiced at the invoice-date rate."),
        new(RoundOffKey, "Boolean", "false", null, true, true,
            "Round sales totals (order estimates, invoices) to the rupee."),
        new(InvoiceFormatKey, "NumberingFormat", "\"SI/{BRANCH}/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of sales invoice numbers, assigned when the invoice is posted (gapless per branch and financial year with {BRANCH})."),
        new(MaxDiscountKey, "Decimal", "10", """{"min":0,"max":100}""", true, true,
            "Discount on a line's making charges, in percent of the making, up to which an invoice is posted without approval."),
        new(RateOverrideToleranceKey, "Decimal", "2", """{"min":0,"max":100}""", true, true,
            "Gold rate below the board rate, in percent, up to which an overridden invoice line is posted without approval."),
        new(ReceiptFormatKey, "NumberingFormat", "\"CR/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of customer receipt numbers (CR/…), assigned when the receipt is posted (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(RefundFormatKey, "NumberingFormat", "\"RF/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of customer refund numbers (RF/…), assigned when the refund is posted (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(CreditLimitActionKey, "Enum", "\"Warn\"", """{"values":["Warn","Block","Approve"]}""", true, true,
            "What a credit invoice that takes the customer above the credit limit does: Warn (posted with a warning), Block (refused) or Approve (sent for approval)."),
        new(KycThresholdKey, "Decimal", "200000", """{"min":0}""", true, true,
            "Invoice total or order advance from which the customer must be named with a verified KYC record (0 = rule off)."),
        new(CashLimitKey, "Decimal", "200000", """{"min":0}""", true, true,
            "Cash received from one customer on one day (invoices, order advances, receipts) from which a further cash payment is refused (0 = rule off)."),
        new(ReturnFormatKey, "NumberingFormat", "\"CN/{BRANCH}/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of GST credit note numbers (CN/…), assigned when a sales return is posted (gapless per branch and financial year with {BRANCH})."),
        new(ReturnMaxDaysKey, "Integer", "30", """{"min":0,"max":3650}""", true, true,
            "Days after the invoice date within which its pieces can be returned (0 = no window)."),
        new(OldGoldFormatKey, "NumberingFormat", "\"OG/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of old-gold receipt numbers (OG/…), assigned when the receipt is posted (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(OldGoldReturnFormatKey, "NumberingFormat", "\"OGR/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of old-gold balance return numbers (OGR/…), assigned when the return is posted (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(OldGoldDeductionKey, "Decimal", "0", """{"min":0,"max":30}""", true, true,
            "Melting / testing deduction taken from the fine weight of old gold, in percent; a lower deduction on a line needs sales.oldgold.override."),
        new(OldGoldCashPayoutLimitKey, "Decimal", "10000", """{"min":0}""", true, true,
            "Cash paid to one customer on one day for old gold (receipts and balance returns) from which a further cash payout is refused (0 = rule off)."),
    ];
}

/// <summary>Values of <c>sales.credit.limit-action</c> (SalesReturnsAndReceipts.md §4.1).</summary>
public static class CreditLimitActions
{
    public const string Warn = "Warn";
    public const string Block = "Block";
    public const string Approve = "Approve";

    public static IReadOnlyList<string> All { get; } = [Warn, Block, Approve];
}

/// <summary>Attachment owner types served by Sales (Document service routes <c>sales.*</c> here, L15).</summary>
public static class SalesAttachmentOwners
{
    public const string OrderLine = "sales.order-line";
}
