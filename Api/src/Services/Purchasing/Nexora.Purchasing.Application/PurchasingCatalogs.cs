using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.Purchasing.Application;

/// <summary>Permission keys of the Purchasing service (SupplierBills.md §1.11, Y19; plan §9.2).</summary>
public static class PurchasingPermissions
{
    public const string BillView = "purchasing.bill.view";
    public const string BillCreate = "purchasing.bill.create";
    public const string BillPost = "purchasing.bill.post";
    public const string BillExport = "purchasing.bill.export";
    public const string BillOverrideTax = "purchasing.bill.override-tax";
    public const string BillApprove = "purchasing.bill.approve";
    public const string PaymentView = "purchasing.payment.view";
    public const string PaymentCreate = "purchasing.payment.create";
    public const string PaymentPost = "purchasing.payment.post";
    public const string PaymentDiscount = "purchasing.payment.discount";
    public const string PaymentExport = "purchasing.payment.export";
    public const string PaymentApprove = "purchasing.payment.approve";
    public const string ReturnView = "purchasing.return.view";
    public const string ReturnCreate = "purchasing.return.create";
    public const string ReturnPost = "purchasing.return.post";
    public const string ReturnExport = "purchasing.return.export";
    public const string ReturnApprove = "purchasing.return.approve";
    public const string JobWorkView = "purchasing.jobwork.view";
    public const string JobWorkCreate = "purchasing.jobwork.create";
    public const string JobWorkIssue = "purchasing.jobwork.issue";
    public const string JobWorkReceive = "purchasing.jobwork.receive";
    public const string JobWorkExport = "purchasing.jobwork.export";
    public const string MetalView = "purchasing.metal.view";
    public const string MetalExport = "purchasing.metal.export";
    public const string MetalSettle = "purchasing.metal.settle";
    public const string MetalApprove = "purchasing.metal.approve";

    /// <summary>C11b (E-C11-5, O26): service-only – the Reporting reconciliation reads source events, stock legs and job-work balances.</summary>
    public const string AccountingReconcile = "purchasing.accounting.reconcile";

    /// <summary>C12a (E-C12-3, R4): service-only – the Reporting projections read posted bills and returns (gRPC <c>ReportingFeed</c>).</summary>
    public const string ReportingFeed = "purchasing.reporting.feed";

    /// <summary>Stock values (lot and piece cost) on job-work documents (Inventory's key, forwarded user claim).</summary>
    public const string CostView = "inventory.cost.view";

    /// <summary>Full GSTIN of the supplier on the bill (Party's reveal key, Phase4_Overview.md §4.8).</summary>
    public const string TaxIdReveal = "parties.taxid.reveal";

    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(BillView, "View supplier bills, their lines, tax, approval, accounting and stock status."),
        new(BillCreate, "Create, change and cancel draft supplier bills and attach the scanned bill."),
        new(BillPost, "Post supplier bills (submitted for approval, then numbered and posted)."),
        new(BillExport, "Export supplier bills."),
        new(BillOverrideTax, "Use a tax code other than the line category's default on a supplier bill."),
        new(BillApprove, "Approve supplier bills (used in Workflow rules for the purchasing.bill types)."),
        new(PaymentView, "View supplier payments, their allocations, approval and accounting status, and a supplier's open bills."),
        new(PaymentCreate, "Create, change and cancel draft supplier payments."),
        new(PaymentPost, "Post supplier payments (submitted for approval, then numbered and posted)."),
        new(PaymentDiscount, "Change the early payment discount proposed on a supplier payment."),
        new(PaymentExport, "Export supplier payments."),
        new(PaymentApprove, "Approve supplier payments (used in Workflow rules for the purchasing.payment type)."),
        new(ReturnView, "View purchase returns (debit notes), their lines, approval, stock and accounting status, and what a bill can still return."),
        new(ReturnCreate, "Create, change and cancel draft purchase returns."),
        new(ReturnPost, "Post purchase returns (submitted for approval, then numbered and posted) and retry a failed stock issue."),
        new(ReturnExport, "Export purchase returns."),
        new(ReturnApprove, "Approve purchase returns (used in Workflow rules for the purchasing.return type)."),
        new(JobWorkView, "View job orders, karigar metal issues and returns, job-work receipts and their stock and accounting status."),
        new(JobWorkCreate, "Create, change, confirm, complete and cancel job orders."),
        new(JobWorkIssue, "Create, change, cancel and post karigar metal issues and returns, and retry a failed stock posting."),
        new(JobWorkReceive, "Create, change, cancel and post job-work receipts (finished pieces from karigars), and retry a failed stock posting."),
        new(JobWorkExport, "Export job orders, karigar metal documents and job-work receipts."),
        new(MetalView, "View karigar metal balances, owed metal and the karigar metal ledger, and fine-gold settlements."),
        new(MetalExport, "Export karigar metal balances, ledgers and fine-gold settlements."),
        new(MetalSettle, "Create, change, cancel and post fine-gold settlements (metal owed to karigars settled with bullion), and retry a failed stock posting."),
        new(MetalApprove, "Approve fine-gold settlements (used in Workflow rules for the purchasing.metal-settlement type)."),
        new(AccountingReconcile, "Read the accounting source events, stock legs and karigar job-work balances for the operational reconciliation (held by the Reporting service's identity; refused for user tokens)."),
        new(ReportingFeed, "Read posted supplier bills, purchase returns and the karigar metal ledger for the operational reports (held by the Reporting service's identity; refused for user tokens)."),
        new("platform.dead-letter.view", "View failed messages (dead letters) of the service."),
        new("platform.dead-letter.replay", "Replay a failed message (dead letter) of the service."),
    ];
}

/// <summary>Business settings of the Purchasing service (SupplierBills.md §1.11).</summary>
public static class PurchasingSettingCatalog
{
    public const string ServiceName = "nexora-purchasing";
    public const string BillFormatKey = "numbering.purchase-bill.format";
    public const string AttachmentRequiredKey = "purchasing.bill.attachment-required";
    public const string MaxRoundOffKey = "purchasing.bill.max-round-off";
    public const string TimeZoneKey = "general.time-zone";
    public const string PaymentFormatKey = "numbering.supplier-payment.format";
    public const string CashLimitKey = "purchasing.payment.cash-limit";
    public const string MaxChequeDaysKey = "purchasing.payment.max-cheque-days";
    public const string ReturnFormatKey = "numbering.purchase-return.format";
    public const string JobOrderFormatKey = "numbering.job-order.format";
    public const string MetalIssueFormatKey = "numbering.metal-issue.format";
    public const string MetalReturnFormatKey = "numbering.metal-return.format";
    public const string JobReceiptFormatKey = "numbering.job-receipt.format";
    public const string MetalSettlementFormatKey = "numbering.metal-settlement.format";

    public const string DefaultBillFormat = "PB/{FY:yy-yy}/{SEQ:4}";
    public const bool DefaultAttachmentRequired = true;
    public const decimal DefaultMaxRoundOff = 1.00m;
    public const string DefaultPaymentFormat = "PP/{FY:yy-yy}/{SEQ:4}";
    public const decimal DefaultCashLimit = 10000.00m;
    public const int DefaultMaxChequeDays = 90;
    public const string DefaultReturnFormat = "DN/{FY:yy-yy}/{SEQ:4}";
    public const string DefaultJobOrderFormat = "JO/{FY:yy-yy}/{SEQ:4}";
    public const string DefaultMetalIssueFormat = "MI/{FY:yy-yy}/{SEQ:4}";
    public const string DefaultMetalReturnFormat = "MR/{FY:yy-yy}/{SEQ:4}";
    public const string DefaultJobReceiptFormat = "JR/{FY:yy-yy}/{SEQ:4}";
    public const string DefaultMetalSettlementFormat = "MS/{FY:yy-yy}/{SEQ:4}";

    public static IReadOnlyList<SettingDeclaration> Definitions { get; } =
    [
        new(BillFormatKey, "NumberingFormat", "\"PB/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of supplier bill numbers (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(AttachmentRequiredKey, "Boolean", "true", null, true, true,
            "A supplier bill can be posted only with its scanned bill attached."),
        new(MaxRoundOffKey, "Decimal", "1.00", """{"min":0,"max":10}""", true, true,
            "Largest round-off (plus or minus) a supplier bill may carry to match the supplier's printed total."),
        new(PaymentFormatKey, "NumberingFormat", "\"PP/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of supplier payment numbers (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(CashLimitKey, "Decimal", "10000.00", """{"min":0,"max":100000000}""", true, true,
            "Most a supplier may be paid in cash on one day (all cash payments of the day together); 0 = no limit. The legal limit is to be confirmed by the client."),
        new(MaxChequeDaysKey, "Integer", "90", """{"min":0,"max":365}""", true, true,
            "Largest number of days a cheque date may lie before or after the payment date."),
        new(ReturnFormatKey, "NumberingFormat", "\"DN/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of purchase return (debit note) numbers (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(JobOrderFormatKey, "NumberingFormat", "\"JO/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of job order numbers, assigned when the order is confirmed (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(MetalIssueFormatKey, "NumberingFormat", "\"MI/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of karigar metal issue numbers (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(MetalReturnFormatKey, "NumberingFormat", "\"MR/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of karigar metal return numbers (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(JobReceiptFormatKey, "NumberingFormat", "\"JR/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of job-work receipt numbers (gapless per financial year; add {BRANCH} for a sequence per branch)."),
        new(MetalSettlementFormatKey, "NumberingFormat", "\"MS/{FY:yy-yy}/{SEQ:4}\"", null, true, true,
            "Format of fine-gold settlement numbers (gapless per financial year; add {BRANCH} for a sequence per branch)."),
    ];
}

/// <summary>The Workflow transaction types of Purchasing (configured in <c>Workflow:TransactionTypes</c>, Y12).</summary>
public static class PurchasingApprovalTypes
{
    public const string Bill = "purchasing.bill";
    public const string BillTaxOverride = "purchasing.bill.tax-override";
    public const string Payment = "purchasing.payment";
    public const string Return = "purchasing.return";
    public const string MetalSettlement = "purchasing.metal-settlement";

    public static bool IsBillType(string transactionType) => transactionType is Bill or BillTaxOverride;

    public static bool IsPaymentType(string transactionType) => transactionType is Payment;

    public static bool IsReturnType(string transactionType) => transactionType is Return;

    public static bool IsSettlementType(string transactionType) => transactionType is MetalSettlement;
}

/// <summary>Attachment owner types served by Purchasing (Document service routes <c>purchasing.*</c> here, Y15).</summary>
public static class PurchasingAttachmentOwners
{
    public const string Bill = "purchasing.bill";
}
