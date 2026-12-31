using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.AccountingEngine.Application;

/// <summary>Permission keys of the Accounting Engine (Phase2A_Overview.md §4.5).</summary>
public static class EnginePermissions
{
    public const string JournalView = "accounts.journal.view";
    public const string JournalCreate = "accounts.journal.create";
    public const string JournalEdit = "accounts.journal.edit";
    public const string JournalSubmit = "accounts.journal.submit";
    public const string JournalCancel = "accounts.journal.cancel";
    public const string JournalPost = "accounts.journal.post";
    public const string JournalReverse = "accounts.journal.reverse";
    public const string JournalExport = "accounts.journal.export";

    /// <summary>Phase 3 C9 (M7): attach supporting papers to posted or reversed journals and vouchers.</summary>
    public const string JournalAttach = "accounts.journal.attach";
    public const string LedgerView = "accounts.ledger.view";
    public const string LedgerExport = "accounts.ledger.export";
    public const string TrialBalanceView = "accounts.trial-balance.view";
    public const string TrialBalanceExport = "accounts.trial-balance.export";
    public const string PartyView = "accounts.party.view";
    public const string PartyCreate = "accounts.party.create";
    public const string PartyEdit = "accounts.party.edit";
    public const string PartyDeactivate = "accounts.party.deactivate";
    public const string PartyExport = "accounts.party.export";
    public const string PartyMigrate = "accounts.party.migrate";
    public const string AllocationManage = "accounts.allocation.manage";
    public const string OpeningView = "accounts.opening.view";
    public const string OpeningEdit = "accounts.opening.edit";
    public const string OpeningFinalise = "accounts.opening.finalise";
    public const string PostingExceptionView = "accounts.posting-exception.view";
    public const string PostingExceptionReprocess = "accounts.posting-exception.reprocess";
    public const string PostingExceptionDiscard = "accounts.posting-exception.discard";
    public const string PostingReconciliationView = "accounts.posting-reconciliation.view";
    public const string BankView = "accounts.bank.view";
    public const string BankConfigure = "accounts.bank.configure";
    public const string BankReconcile = "accounts.bank.reconcile";
    public const string VoucherView = "accounts.voucher.view";
    public const string VoucherCreate = "accounts.voucher.create";
    public const string VoucherEdit = "accounts.voucher.edit";
    public const string VoucherSubmit = "accounts.voucher.submit";
    public const string VoucherCancel = "accounts.voucher.cancel";
    public const string VoucherPost = "accounts.voucher.post";
    public const string VoucherReverse = "accounts.voucher.reverse";
    public const string VoucherExport = "accounts.voucher.export";
    public const string VoucherPrint = "accounts.voucher.print";

    /// <summary>Phase 3: the Reporting service's ledger feed (service tokens only).</summary>
    public const string LedgerFeed = "accounts.ledger.feed";

    /// <summary>Phase 4 C6: a party's open items and the bank / cash accounts for operational payment screens (service tokens only).</summary>
    public const string PayablesLookup = "accounts.payables.lookup";

    /// <summary>Phase 4 C8b: the bank / cash accounts (and open items) for customer screens of the Sales service (service tokens only).</summary>
    public const string ReceivablesLookup = "accounts.receivables.lookup";

    /// <summary>The permissions this service enforces (published to User Administration at startup).</summary>
    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(PartyView, "View customers and suppliers, their open items, ledger and the sub-ledger check."),
        new(PartyCreate, "Create customers and suppliers."),
        new(PartyEdit, "Edit customers and suppliers and see their full tax id."),
        new(PartyDeactivate, "Deactivate and reactivate customers and suppliers."),
        new(PartyExport, "Export the customer and supplier list."),
        new(PartyMigrate, "Export the Phase 2B parties and switch a company to the Party service (held by the Party service's service identity)."),
        new(AllocationManage, "Allocate customer and supplier open items against each other and reverse allocations."),
        new(OpeningView, "View the company's opening balances."),
        new(OpeningEdit, "Enter and change the draft opening balances."),
        new(OpeningFinalise, "Finalise the opening balances (difference to the flagged account) and submit them for approval."),
        new(PostingExceptionView, "View accounting events that could not be posted automatically."),
        new(PostingExceptionReprocess, "Reprocess posting exceptions after the cause was fixed."),
        new(PostingExceptionDiscard, "Discard posting exceptions (with a reason; the source module is told)."),
        new(PostingReconciliationView, "View the reconciliation of accounting events, automatic journals and exceptions."),
        new(BankView, "View bank and cash accounts, their book balances and transactions."),
        new(BankConfigure, "Create and edit bank and cash accounts and see full account numbers."),
        new(BankReconcile, "Reconcile bank accounts with bank statements."),
        new(VoucherView, "View receipt, payment and contra vouchers."),
        new(VoucherCreate, "Create and copy vouchers."),
        new(VoucherEdit, "Edit draft vouchers."),
        new(VoucherSubmit, "Submit vouchers for approval and withdraw own submissions."),
        new(VoucherCancel, "Cancel draft and approved vouchers."),
        new(VoucherPost, "Post approved vouchers to the general ledger."),
        new(VoucherReverse, "Reverse posted vouchers."),
        new(VoucherExport, "Export the voucher list."),
        new(VoucherPrint, "Print vouchers."),
        new(JournalView, "View journals, their lines, history and ledger entries."),
        new(JournalCreate, "Create and copy journals."),
        new(JournalEdit, "Edit draft journals."),
        new(JournalSubmit, "Submit journals for approval and withdraw own submissions."),
        new(JournalCancel, "Cancel draft and approved journals."),
        new(JournalPost, "Post approved journals to the general ledger."),
        new(JournalReverse, "Reverse posted journals."),
        new(JournalExport, "Export the journal list."),
        new(JournalAttach, "Attach supporting documents to posted or reversed journals and vouchers (before posting the edit permission applies)."),
        new(LedgerView, "View the general ledger of an account."),
        new(LedgerExport, "Export the general ledger."),
        new(TrialBalanceView, "View the trial balance."),
        new(TrialBalanceExport, "Export the trial balance."),
        new(LedgerFeed, "Read the posted ledger feed for reporting (held by the Reporting service's identity; refused for user tokens)."),
        new(PayablesLookup, "Read a party's open items and the bank / cash accounts for payment screens (held by the Purchasing service's identity; refused for user tokens)."),
        new(ReceivablesLookup, "Read a party's open items and the bank / cash accounts for customer screens (held by the Sales service's identity; refused for user tokens)."),
    ];
}

/// <summary>
/// Business settings declared by the Accounting Engine (Phase2A_Overview.md §4.6): approval policy (read at submit and sent
/// to the Workflow, Phase2A_Sprint8_Plan.md D-C7-1) and reversal settings (used from C8).
/// </summary>
public static class EngineSettingCatalog
{
    public const string ServiceName = "nexora-engine";
    public const string ReversalDefaultDateKey = "accounts.reversal.default-date";
    public const string ReversalNumberFormatKey = "numbering.reversal.format";
    public const string ApprovalRequiredKey = "accounts.journal.approval-required";
    public const string ManualLinesKey = "accounts.control-account.manual-lines";
    public const string VoucherNumberFormatKey = "numbering.voucher.format";
    public const string VoucherApprovalRequiredKey = "accounts.voucher.approval-required";
    public const string AllocationAutoSuggestKey = "accounts.allocation.auto-suggest";

    public static IReadOnlyList<SettingDeclaration> Definitions { get; } =
    [
        new(AllocationAutoSuggestKey, "Boolean", "true", null, true, true,
            "Receipt and payment vouchers: true pre-fills the allocation panel with the oldest-due-first suggestion; false leaves it empty."),
        new(VoucherApprovalRequiredKey, "Boolean", "false", null, true, true,
            "When no approval rule applies to a submitted receipt, payment or contra voucher: false approves it automatically, true rejects it (an approval rule is required)."),
        new(ManualLinesKey, "Enum", "\"Block\"", """{"values":["Block","Warn"]}""", true, true,
            "Lines on receivable / payable control accounts without a customer or supplier: Block refuses them, Warn accepts them with a warning."),
        new(ReversalDefaultDateKey, "Enum", "\"original\"", """{"values":["original","today"]}""", true, true,
            "Default date of a reversal journal: the original journal's date or today."),
        new(ReversalNumberFormatKey, "NumberingFormat", "\"RV-{FY}-{SEQ:6}\"", null, false, true,
            "Number format of reversal journals. Tokens: {TYPE} {FY} {YYYY} {MM} {BRANCH} and exactly one {SEQ:n} (n = 3-10)."),
        new(ApprovalRequiredKey, "Boolean", "false", null, true, true,
            "When no approval rule applies to a submitted journal: false approves it automatically, true rejects it (an approval rule is required)."),
    ];
}
