namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>
/// The source document of an accounting event (AccountingEventMapping.md §1.4): which module and document caused it and
/// the dimensions the mapping may use. <c>OrganizationId</c> of the event is the company.
/// </summary>
/// <param name="OrganizationUnitId">Branch of the document (or the company id).</param>
/// <param name="SourceModule">Publishing module, e.g. <c>Sales</c>.</param>
/// <param name="SourceDocumentType">Document type, e.g. <c>SalesInvoice</c>.</param>
/// <param name="SourceDocumentId">Id of the document in the module.</param>
/// <param name="DocumentNumber">Number shown to users (document reference of the open item).</param>
/// <param name="DocumentDate">Accounting date.</param>
/// <param name="Narration">Journal narration.</param>
/// <param name="PartyId">Customer / supplier (Engine party id).</param>
/// <param name="BankAccountId">Bank / cash account (advances).</param>
/// <param name="PaymentMethod">Payment method code (mapping dimension).</param>
/// <param name="DueDate">Due date of an invoice.</param>
public sealed record AccountingSourceDocument(
    Guid OrganizationUnitId,
    string SourceModule,
    string SourceDocumentType,
    string SourceDocumentId,
    string DocumentNumber,
    DateOnly DocumentDate,
    string? Narration,
    Guid? PartyId,
    Guid? BankAccountId,
    string? PaymentMethod,
    DateOnly? DueDate);

/// <summary>A customer paid in advance (event <c>CUSTOMER_ADVANCE_RECEIVED</c>).</summary>
public sealed record CustomerAdvanceReceivedV1(AccountingSourceDocument Document, decimal Amount) : IntegrationEvent;

/// <summary>A supplier was paid in advance (event <c>SUPPLIER_ADVANCE_PAID</c>).</summary>
public sealed record SupplierAdvancePaidV1(AccountingSourceDocument Document, decimal Amount) : IntegrationEvent;

/// <summary>A sales invoice was posted (event <c>SALES_INVOICE_POSTED</c>); Gross = Net + Tax, Net after discount.</summary>
public sealed record SalesInvoicePostedV1(AccountingSourceDocument Document, decimal GrossAmount, decimal NetAmount, decimal TaxAmount, decimal DiscountAmount) : IntegrationEvent;

/// <summary>A purchase invoice was posted (event <c>PURCHASE_INVOICE_POSTED</c>).</summary>
public sealed record PurchaseInvoicePostedV1(AccountingSourceDocument Document, decimal GrossAmount, decimal NetAmount, decimal TaxAmount, decimal DiscountAmount) : IntegrationEvent;

/// <summary>Published by the Accounting Engine when an accounting event was posted (also after a reprocess).</summary>
public sealed record AccountingPostingCompletedV1(Guid SourceEventId, string SourceDocumentId, Guid JournalId, string JournalNumber) : IntegrationEvent;

/// <summary>Published by the Accounting Engine when an accounting event became a posting exception or was discarded (<c>discarded</c>).</summary>
public sealed record AccountingPostingFailedV1(Guid SourceEventId, string SourceDocumentId, string ReasonCode, string Message) : IntegrationEvent;
