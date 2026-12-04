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

/// <summary>An accounting event in the pipeline's own shape (also the frozen payload of an exception).</summary>
public sealed record AccountingEventPayload(Guid EventId, Guid OrganizationId, string EventCode, AccountingSourceDocument Document, IReadOnlyDictionary<string, decimal> Components)
{
    public const string CustomerAdvance = "CUSTOMER_ADVANCE_RECEIVED";
    public const string SupplierAdvance = "SUPPLIER_ADVANCE_PAID";
    public const string SalesInvoice = "SALES_INVOICE_POSTED";
    public const string PurchaseInvoice = "PURCHASE_INVOICE_POSTED";

    /// <summary>Customer events use the party's receivable account, supplier events the payable account.</summary>
    public bool IsCustomerEvent => EventCode is CustomerAdvance or SalesInvoice;

    public static AccountingEventPayload From(CustomerAdvanceReceivedV1 e) => New(e, CustomerAdvance, e.Document, new() { ["Amount"] = e.Amount });

    public static AccountingEventPayload From(SupplierAdvancePaidV1 e) => New(e, SupplierAdvance, e.Document, new() { ["Amount"] = e.Amount });

    public static AccountingEventPayload From(SalesInvoicePostedV1 e) => New(e, SalesInvoice, e.Document, Invoice(e.GrossAmount, e.NetAmount, e.TaxAmount, e.DiscountAmount));

    public static AccountingEventPayload From(PurchaseInvoicePostedV1 e) => New(e, PurchaseInvoice, e.Document, Invoice(e.GrossAmount, e.NetAmount, e.TaxAmount, e.DiscountAmount));

    private static Dictionary<string, decimal> Invoice(decimal gross, decimal net, decimal tax, decimal discount) =>
        new() { ["GrossAmount"] = gross, ["NetAmount"] = net, ["TaxAmount"] = tax, ["DiscountAmount"] = discount };

    private static AccountingEventPayload New(Contracts.IntegrationEvents.IntegrationEvent e, string code, AccountingSourceDocument document, Dictionary<string, decimal> components) =>
        new(e.EventId, e.OrganizationId ?? Guid.Empty, code, document, components);
}

/// <summary>A resolved line from <c>MappingResolver</c> (fixed accounts with their facts).</summary>
public sealed record ResolvedEventLine(string Component, string Side, decimal Amount, string AccountSource, Guid? LedgerAccountId, string? AccountRole, bool AccountActive, bool AccountPostingAllowed, string? ControlKind);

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
