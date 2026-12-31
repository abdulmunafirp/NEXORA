using FluentValidation;
using Nexora.AccountingEngine.Domain.AutoPosting;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.AutoPosting;

/// <summary>Reason codes of posting exceptions (AccountingEventMapping.md §1.5).</summary>
public static class PostingReasons
{
    public const string MappingMissing = "mapping.missing";
    public const string MappingUnbalanced = "mapping.unbalanced";
    public const string PeriodNotFound = "period.not_found";
    public const string PeriodNotOpen = "period.not_open";
    public const string AccountInactive = "account.inactive";
    public const string AccountNotPostable = "account.not_postable";
    public const string PartyUnknown = "party.unknown";
    public const string PartyInactive = "party.inactive";
    public const string PartyTypeMismatch = "party.type_mismatch";
    public const string BankAccountUnknown = "bank_account.unknown";
    public const string PayloadInvalid = "payload.invalid";
    public const string JournalUnbalanced = "journal.unbalanced";
    public const string Discarded = "discarded";
}

/// <summary>How an event's allocations by document ref are applied (SupplierPayments.md §1.5).</summary>
public static class AllocationModes
{
    /// <summary>Every allocation in full; a missing or short open item fails the posting (posting exception with the allocation reason).</summary>
    public const string Exact = "Exact";

    /// <summary>As far as the open item is still open; the rest stays on the event's own open item (debit notes).</summary>
    public const string UpToOpen = "UpToOpen";
}

/// <summary><c>Posting</c> settings: the system actor, bulk limit and the reconciliation job.</summary>
public sealed class AutoPostingOptions
{
    public const string SectionName = "Posting";

    public const string SystemActor = "system:accounting-events";

    public int BulkMax { get; set; } = 100;

    /// <summary>Minutes between runs of the reconciliation check (0 = off).</summary>
    public int ReconciliationIntervalMinutes { get; set; } = 30;

    public int ExceptionAgeWarningHours { get; set; } = 24;
}

/// <summary>A business reason why an event cannot be posted: the event becomes a posting exception (no retry).</summary>
public sealed class PostingFailure(string reasonCode, string message) : Exception(message)
{
    public string ReasonCode { get; } = reasonCode;
}

/// <summary>
/// An accounting event in the pipeline's own shape (also the frozen payload of an exception). <c>Lines</c> are the component
/// amounts per item category of events that have them (W2); <c>Components</c> then hold their sums per component. Payloads
/// stored before W2 have no <c>Lines</c> and resolve from <c>Components</c> as before. <c>Allocations</c> (C6, Z4) settle open items
/// by document ref in the posting transaction, <c>AllocationMode</c> <see cref="AllocationModes.Exact"/> or <see cref="AllocationModes.UpToOpen"/>;
/// older payloads have none. <c>PartyItemKind</c> (C6b, E-C6-2) sets the kind of the party open items (<c>CreditNote</c> for debit notes);
/// without it the existing rule applies. <c>SettleOwnItems</c> (C9, E-C9-3) settles the journal's own debit and credit party items against
/// each other before the allocations (an invoice paid in the same journal); older payloads have it false.
/// </summary>
public sealed record AccountingEventPayload(Guid EventId, Guid OrganizationId, string EventCode, AccountingSourceDocument Document, IReadOnlyDictionary<string, decimal> Components,
    IReadOnlyList<AccountingComponentLine>? Lines = null, IReadOnlyList<AccountingAllocation>? Allocations = null, string? AllocationMode = null,
    string? PartyItemKind = null, bool SettleOwnItems = false)
{
    public const string CustomerAdvance = "CUSTOMER_ADVANCE_RECEIVED";
    public const string SupplierAdvance = "SUPPLIER_ADVANCE_PAID";
    public const string SalesInvoice = "SALES_INVOICE_POSTED";
    public const string PurchaseInvoice = "PURCHASE_INVOICE_POSTED";
    public const string StockAdjustment = "STOCK_ADJUSTMENT_POSTED";
    public const string MetalLoss = "METAL_LOSS_POSTED";
    public const string PurchaseBill = "PURCHASE_BILL_POSTED";
    public const string SupplierPayment = "SUPPLIER_PAYMENT_MADE";
    public const string PurchaseReturn = "PURCHASE_RETURN_POSTED";
    public const string JobWorkMetal = "JOBWORK_METAL_ISSUED";
    public const string JobWorkReceipt = "JOBWORK_METAL_RECEIVED";
    public const string MetalSettlement = "METAL_SETTLEMENT_POSTED";
    public const string SalesOrderCancelled = "SALES_ORDER_CANCELLED";
    public const string SalesTaxInvoice = "SALES_TAX_INVOICE_POSTED";
    public const string StockIssuedForSale = "STOCK_ISSUED_FOR_SALE";
    public const string CustomerReceipt = "CUSTOMER_RECEIPT_RECEIVED";
    public const string CustomerRefund = "CUSTOMER_REFUND_PAID";
    public const string SalesReturn = "SALES_RETURN_POSTED";
    public const string StockReturnedFromSale = "STOCK_RETURNED_FROM_SALE";
    public const string OldGoldReceived = "OLD_GOLD_RECEIVED";
    public const string OldGoldBalanceReturned = "OLD_GOLD_BALANCE_RETURNED";

    /// <summary>Customer events use the party's receivable account, supplier events the payable account.</summary>
    public bool IsCustomerEvent => EventCode is CustomerAdvance or SalesInvoice or SalesOrderCancelled or SalesTaxInvoice or CustomerReceipt or CustomerRefund or SalesReturn;

    public static AccountingEventPayload From(CustomerAdvanceReceivedV1 e) => New(e, CustomerAdvance, e.Document, new() { ["Amount"] = e.Amount });

    public static AccountingEventPayload From(SupplierAdvancePaidV1 e) => New(e, SupplierAdvance, e.Document, new() { ["Amount"] = e.Amount });

    public static AccountingEventPayload From(SalesInvoicePostedV1 e) => New(e, SalesInvoice, e.Document, Invoice(e.GrossAmount, e.NetAmount, e.TaxAmount, e.DiscountAmount));

    public static AccountingEventPayload From(PurchaseInvoicePostedV1 e) => New(e, PurchaseInvoice, e.Document, Invoice(e.GrossAmount, e.NetAmount, e.TaxAmount, e.DiscountAmount));

    public static AccountingEventPayload From(StockAdjustmentPostedV1 e) => WithLines(e, StockAdjustment, e.Document, e.Lines);

    public static AccountingEventPayload From(MetalLossPostedV1 e) => WithLines(e, MetalLoss, e.Document, e.Lines);

    public static AccountingEventPayload From(PurchaseBillAccountingPostedV1 e) => WithLines(e, PurchaseBill, e.Document, e.Lines);

    public static AccountingEventPayload From(SupplierPaymentAccountingPostedV1 e) =>
        WithLines(e, SupplierPayment, e.Document, e.Lines) with { Allocations = (e.Allocations ?? []).ToList(), AllocationMode = AllocationModes.Exact };

    public static AccountingEventPayload From(PurchaseReturnAccountingPostedV1 e) =>
        WithLines(e, PurchaseReturn, e.Document, e.Lines) with
        {
            Allocations = (e.Allocations ?? []).ToList(), AllocationMode = AllocationModes.UpToOpen, PartyItemKind = Domain.Parties.OpenItemKinds.CreditNote,
        };

    public static AccountingEventPayload From(JobWorkMetalAccountingPostedV1 e) => WithLines(e, JobWorkMetal, e.Document, e.Lines);

    public static AccountingEventPayload From(JobWorkReceiptAccountingPostedV1 e) => WithLines(e, JobWorkReceipt, e.Document, e.Lines);

    public static AccountingEventPayload From(MetalSettlementAccountingPostedV1 e) => WithLines(e, MetalSettlement, e.Document, e.Lines);

    /// <summary>C14a: old-gold receipt (OldGoldExchange.md §4.1) – metal received against the payment or the customer metal payable; no party line.</summary>
    public static AccountingEventPayload From(OldGoldReceivedAccountingPostedV1 e) => WithLines(e, OldGoldReceived, e.Document, e.Lines);

    public static AccountingEventPayload From(OldGoldBalanceReturnedAccountingPostedV1 e) => WithLines(e, OldGoldBalanceReturned, e.Document, e.Lines);

    /// <summary>Sales order cancellation (SalesOrders.md §4.2): refund and forfeit debit the customer; each advance receipt is settled exactly.</summary>
    public static AccountingEventPayload From(SalesOrderCancellationAccountingPostedV1 e) =>
        WithLines(e, SalesOrderCancelled, e.Document, e.Lines) with { Allocations = (e.Allocations ?? []).ToList(), AllocationMode = AllocationModes.Exact };

    /// <summary>
    /// Sales tax invoice (SalesInvoices.md §4.1, C9 M21): the invoice item is settled by the journal's own tender items (<c>SettleOwnItems</c>),
    /// then each advance receipt named in the allocations is settled exactly.
    /// </summary>
    public static AccountingEventPayload From(SalesTaxInvoiceAccountingPostedV1 e) =>
        WithLines(e, SalesTaxInvoice, e.Document, e.Lines) with { Allocations = (e.Allocations ?? []).ToList(), AllocationMode = AllocationModes.Exact, SettleOwnItems = true };

    /// <summary>Customer receipt (SalesReturnsAndReceipts.md §2.4): each invoice or opening item named is settled exactly; the rest stays an advance.</summary>
    public static AccountingEventPayload From(CustomerReceiptAccountingPostedV1 e) =>
        WithLines(e, CustomerReceipt, e.Document, e.Lines) with { Allocations = (e.Allocations ?? []).ToList(), AllocationMode = AllocationModes.Exact };

    /// <summary>Customer refund (SalesReturnsAndReceipts.md §3): each advance, receipt on account or credit note named is settled exactly.</summary>
    public static AccountingEventPayload From(CustomerRefundAccountingPostedV1 e) =>
        WithLines(e, CustomerRefund, e.Document, e.Lines) with { Allocations = (e.Allocations ?? []).ToList(), AllocationMode = AllocationModes.Exact };

    /// <summary>
    /// Sales return / credit note (SalesReturnsAndReceipts.md §5.4, C10 N20): the party credit is a <c>CreditNote</c> item, settled first by the
    /// journal's own refund items (<c>SettleOwnItems</c>), then applied to the invoice up to its open amount; any rest stays an open credit note.
    /// </summary>
    public static AccountingEventPayload From(SalesReturnAccountingPostedV1 e) =>
        WithLines(e, SalesReturn, e.Document, e.Lines) with
        {
            Allocations = (e.Allocations ?? []).ToList(), AllocationMode = AllocationModes.UpToOpen, PartyItemKind = Domain.Parties.OpenItemKinds.CreditNote, SettleOwnItems = true,
        };

    /// <summary>Cost-of-sales reversal of a sales return's pieces (SalesReturnsAndReceipts.md §5.4): no party line.</summary>
    public static AccountingEventPayload From(StockReturnedFromSaleV1 e) => WithLines(e, StockReturnedFromSale, e.Document, e.Lines);

    /// <summary>Cost of sales of an invoice's pieces (SalesInvoices.md §4.2): no party line.</summary>
    public static AccountingEventPayload From(StockIssuedForSaleV1 e) => WithLines(e, StockIssuedForSale, e.Document, e.Lines);

    /// <summary>The amounts the mapping resolves: the lines with their categories, or the components without one.</summary>
    public IReadOnlyList<AccountingComponentLine> Amounts() =>
        Lines is { Count: > 0 } ? Lines : Components.Select(c => new AccountingComponentLine(c.Key, c.Value, null)).ToList();

    private static AccountingEventPayload WithLines(Contracts.IntegrationEvents.IntegrationEvent e, string code, AccountingSourceDocument document, IReadOnlyList<AccountingComponentLine>? lines)
    {
        var list = (lines ?? []).ToList();
        var components = list.GroupBy(l => l.Component, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount), StringComparer.Ordinal);
        return new(e.EventId, e.OrganizationId ?? Guid.Empty, code, document, components, list);
    }

    private static Dictionary<string, decimal> Invoice(decimal gross, decimal net, decimal tax, decimal discount) =>
        new() { ["GrossAmount"] = gross, ["NetAmount"] = net, ["TaxAmount"] = tax, ["DiscountAmount"] = discount };

    private static AccountingEventPayload New(Contracts.IntegrationEvents.IntegrationEvent e, string code, AccountingSourceDocument document, Dictionary<string, decimal> components) =>
        new(e.EventId, e.OrganizationId ?? Guid.Empty, code, document, components);
}

/// <summary>A resolved line from <c>MappingResolver</c> (fixed accounts with their facts).</summary>
public sealed record ResolvedEventLine(string Component, string Side, decimal Amount, string AccountSource, Guid? LedgerAccountId, string? AccountRole, bool AccountActive, bool AccountPostingAllowed, string? ControlKind,
    string? ItemCategory = null);

public sealed record EventResolution(bool EventKnown, IReadOnlyList<ResolvedEventLine> Lines, string? Problem, string? Message);

/// <summary><c>MappingResolver.Resolve</c> through gRPC (user token in a request, the service token in consumers).</summary>
public interface IEventMappingResolver
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer (transient).</exception>
    Task<EventResolution> ResolveAsync(AccountingEventPayload payload, CancellationToken cancellationToken);
}

public sealed record ExceptionSearch(Guid OrganizationId, string? Status, string? EventCode, string? Reason, int PageNumber, int PageSize);

/// <summary>Persistence of processed events and posting exceptions.</summary>
public interface IAutoPostingRepository
{
    Task<ProcessedAccountingEvent?> GetProcessedAsync(Guid eventId, CancellationToken cancellationToken);

    void Add(ProcessedAccountingEvent processed);

    void Add(PostingException exception);

    /// <summary>The open exception of an event, regardless of data scope.</summary>
    Task<PostingException?> GetOpenForEventAsync(Guid eventId, CancellationToken cancellationToken);

    Task<PostingException?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<PostingException>> GetManyAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<PagedResult<PostingException>> SearchAsync(ExceptionSearch search, CancellationToken cancellationToken);

    /// <summary>Open exceptions of the company with a document date in the range, regardless of data scope (period close check).</summary>
    Task<int> CountOpenAsync(Guid organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReconciliationFinding>> ReconcileAsync(Guid? organizationId, DateOnly from, DateOnly to, DateTimeOffset staleBefore, CancellationToken cancellationToken);
}

public sealed record PostingExceptionDto(
    Guid Id, Guid OrganizationUnitId, string? UnitCode, Guid SourceEventId, string EventCode, string SourceDocumentId, DateOnly DocumentDate, string Payload, string ReasonCode, string Message,
    int Attempts, string Status, Guid? JournalId, string? JournalNumber, DateTimeOffset CreatedAt, DateTimeOffset? ResolvedAt, string? ResolvedByName, string? DiscardReason, uint RowVersion);

/// <summary>One difference found by the reconciliation (AccountingEventMapping.md §1.6).</summary>
public sealed record ReconciliationFinding(Guid OrganizationId, string Kind, Guid? SourceEventId, string? SourceDocumentId, Guid? JournalId, string Message);

/// <summary>Outcome of one item of a (bulk) reprocess.</summary>
public sealed record ReprocessOutcome(Guid ExceptionId, bool Posted, string Status, string? ReasonCode, string? Message, Guid? JournalId, string? JournalNumber);

public sealed record SearchPostingExceptions(string? Status, string? EventCode, string? Reason, int PageNumber, int PageSize);

public sealed record GetPostingException(Guid Id);

public sealed record ReprocessPostingExceptions(IReadOnlyList<Guid> Ids);

public sealed record DiscardPostingException(Guid Id, string Reason, uint RowVersion);

public sealed record GetPostingReconciliation(DateOnly? From, DateOnly? To);

public sealed class SearchPostingExceptionsValidator : AbstractValidator<SearchPostingExceptions>
{
    public SearchPostingExceptionsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed class ReprocessPostingExceptionsValidator : AbstractValidator<ReprocessPostingExceptions>
{
    public ReprocessPostingExceptionsValidator() =>
        RuleFor(c => c.Ids).NotNull().Must(i => i.Count is > 0 and <= 100).WithErrorCode("posting_exception.bulk_invalid").WithMessage("Choose between 1 and 100 exceptions.");
}

public sealed class DiscardPostingExceptionValidator : AbstractValidator<DiscardPostingException>
{
    public DiscardPostingExceptionValidator() =>
        RuleFor(c => c.Reason).NotEmpty().Must(r => r.Trim().Length >= 10).WithMessage("Give a reason of at least 10 characters.").MaximumLength(PostingException.ReasonMaxLength);
}
