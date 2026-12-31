using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Domain.Receipts;

/// <summary>Status of a customer receipt or refund (SalesReturnsAndReceipts.md §2.3).</summary>
public static class CustomerMoneyStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Posted = "Posted";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    public static IReadOnlyList<string> All { get; } = [Draft, Submitted, Posted, Rejected, Cancelled];
}

/// <summary>Error codes of customer receipts, refunds and the sales controls (SalesReturnsAndReceipts.md §2.2, §3, §4).</summary>
public static class CustomerMoneyErrors
{
    public const string ReceiptCustomerInvalid = "sales.receipt.customer_invalid";
    public const string ReceiptAccountInvalid = "sales.receipt.account_invalid";
    public const string ReceiptAmountInvalid = "sales.receipt.amount_invalid";
    public const string ReceiptChequeInvalid = "sales.receipt.cheque_invalid";
    public const string ReceiptAllocationInvalid = "sales.receipt.allocation_invalid";
    public const string ReceiptOverAllocated = "sales.receipt.over_allocated";
    public const string ReceiptDiscountDenied = "sales.receipt.discount_denied";
    public const string RefundCustomerInvalid = "sales.refund.customer_invalid";
    public const string RefundAccountInvalid = "sales.refund.account_invalid";
    public const string RefundAllocationInvalid = "sales.refund.allocation_invalid";
    public const string RefundAmountMismatch = "sales.refund.amount_mismatch";
    public const string RefundReasonRequired = "sales.refund.reason_required";
    public const string AllocationExceedsOpen = "allocation.exceeds_open";
    public const string CreditLimitExceeded = "sales.credit_limit_exceeded";
    public const string KycRequired = "sales.kyc_required";
    public const string CashLimitExceeded = "sales.cash_limit_exceeded";
}

/// <summary>
/// The header of a receipt or refund as saved: branch, named customer, date (today), mode with its bank / cash account, reference, cheque
/// number and date (<c>Cheque</c>), amount and a note (receipt notes; the refund's reason).
/// </summary>
public sealed record CustomerMoneyHeader(
    Guid UnitId, CustomerSnapshot Customer, DateOnly Date, Guid YearId, string Mode, BankAccountRef Account, string? Reference, string? ChequeNumber, DateOnly? ChequeDate,
    decimal Amount, string? Note);

/// <summary>
/// What receipts and refunds share (SalesReturnsAndReceipts.md §2–§3): a draft is replaced freely; <i>Post</i> submits it to Workflow; the
/// approval posts it (gapless number, frozen with its allocations – repository + DB guard) or rejects it. The Engine's answer is the only later change.
/// </summary>
public abstract class CustomerMoneyDocument : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int ReferenceMaxLength = 60;
    public const int ChequeMaxLength = 20;
    public const int NoteMaxLength = 500;
    public const int ReasonMaxLength = 500;
    public const int MessageMaxLength = 500;
    public const int MaxAllocations = 50;

    public Guid OrganizationId { get; protected set; }

    public Guid OrganizationUnitId { get; protected set; }

    public Guid CustomerId { get; protected set; }

    public string CustomerName { get; protected set; } = string.Empty;

    public string CustomerCode { get; protected set; } = string.Empty;

    public DateOnly DocumentDate { get; protected set; }

    public Guid YearId { get; protected set; }

    public string? Number { get; protected set; }

    public string DraftRef { get; protected set; } = string.Empty;

    public string Status { get; protected set; } = CustomerMoneyStatuses.Draft;

    public string Mode { get; protected set; } = AdvanceModes.Cash;

    public Guid BankAccountId { get; protected set; }

    public string BankAccountName { get; protected set; } = string.Empty;

    public string BankAccountKind { get; protected set; } = string.Empty;

    public string? Reference { get; protected set; }

    public string? ChequeNumber { get; protected set; }

    public DateOnly? ChequeDate { get; protected set; }

    public decimal Amount { get; protected set; }

    public string? Note { get; protected set; }

    public Guid? ApprovalSubmissionId { get; protected set; }

    public string? RejectionReason { get; protected set; }

    public DateTimeOffset? SubmittedAt { get; protected set; }

    public string? SubmittedBy { get; protected set; }

    public DateTimeOffset? PostedAt { get; protected set; }

    public string? PostedBy { get; protected set; }

    public DateTimeOffset? CancelledAt { get; protected set; }

    public string? CancelledBy { get; protected set; }

    public string AccountingStatus { get; protected set; } = SalesAccountingStatuses.NotRequired;

    public Guid? JournalId { get; protected set; }

    public string? JournalNumber { get; protected set; }

    public string? AccountingMessage { get; protected set; }

    public uint RowVersion { get; protected set; }

    /// <summary>The draft reference prefix (<c>RCPT-</c> / <c>RFND-</c>).</summary>
    protected abstract string DraftPrefix { get; }

    /// <summary>Error code of an account that does not match the mode.</summary>
    protected abstract string AccountErrorCode { get; }

    /// <summary>Error code of the header (customer) rules.</summary>
    protected abstract string CustomerErrorCode { get; }

    /// <summary>Submitted to Workflow (no rule → approved at once by Workflow).</summary>
    public void Submit(Guid submissionId, string by, DateTimeOffset at)
    {
        EnsureStatus(CustomerMoneyStatuses.Draft);
        Status = CustomerMoneyStatuses.Submitted;
        ApprovalSubmissionId = submissionId;
        RejectionReason = null;
        SubmittedAt = at;
        SubmittedBy = by;
    }

    /// <summary>Numbered and posted after the approval: allocations freeze; the Engine's answer follows.</summary>
    public void Post(string number, string by, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        EnsureStatus(CustomerMoneyStatuses.Submitted);
        Number = number;
        Status = CustomerMoneyStatuses.Posted;
        PostedAt = at;
        PostedBy = by;
        AccountingStatus = SalesAccountingStatuses.Pending;
        MarkAllocationsPosted();
    }

    /// <summary>Workflow rejected it, or the re-check at the approval failed: <c>Rejected</c> with the reason (final; enter a new document).</summary>
    public void Reject(string reason)
    {
        EnsureStatus(CustomerMoneyStatuses.Submitted);
        Status = CustomerMoneyStatuses.Rejected;
        RejectionReason = Cut(reason, ReasonMaxLength) ?? "Rejected in the approval workflow.";
    }

    public void Cancel(string by, DateTimeOffset at)
    {
        EnsureStatus(CustomerMoneyStatuses.Draft);
        Status = CustomerMoneyStatuses.Cancelled;
        CancelledAt = at;
        CancelledBy = by;
    }

    public void AccountingCompleted(Guid journalId, string journalNumber)
    {
        AccountingStatus = SalesAccountingStatuses.Posted;
        JournalId = journalId;
        JournalNumber = journalNumber;
        AccountingMessage = null;
    }

    public void AccountingFailed(string reasonCode, string message)
    {
        if (AccountingStatus == SalesAccountingStatuses.Posted)
        {
            return;
        }

        AccountingStatus = SalesAccountingStatuses.Failed;
        AccountingMessage = Cut($"{reasonCode}: {message}", MessageMaxLength);
    }

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(SalesErrors.StatusInvalid, $"The document is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    protected static string? Cut(string? value, int max)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return text is null || text.Length <= max ? text : text[..max];
    }

    protected static bool IsMoney(decimal value) => decimal.Round(value, 2) == value;

    protected void Init(Guid id, Guid organizationId)
    {
        Id = id;
        OrganizationId = organizationId;
        DraftRef = DraftPrefix + id.ToString("N")[^8..].ToUpperInvariant();
    }

    /// <summary>Header rules shared by both documents (mode, account kind, cheque number, amount), then the header is applied.</summary>
    protected void ApplyHeader(CustomerMoneyHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        EnsureStatus(CustomerMoneyStatuses.Draft);
        if (!AdvanceModes.All.Contains(header.Mode))
        {
            throw new DomainException(AccountErrorCode, "The mode is Cash, Card, Upi, BankTransfer or Cheque.");
        }

        if (string.Equals(header.Account.Kind, "Cash", StringComparison.Ordinal) != (header.Mode == AdvanceModes.Cash))
        {
            throw new DomainException(AccountErrorCode, header.Mode == AdvanceModes.Cash ? "Cash goes to a cash account." : $"{header.Mode} goes to a bank account.");
        }

        if (header.Amount <= 0m || !IsMoney(header.Amount))
        {
            throw new DomainException(CustomerMoneyErrors.ReceiptAmountInvalid, "The amount is above zero, 2 decimals.");
        }

        if (header.Mode == AdvanceModes.Cheque && string.IsNullOrWhiteSpace(header.ChequeNumber))
        {
            throw new DomainException(CustomerMoneyErrors.ReceiptChequeInvalid, "Enter the cheque number.");
        }

        OrganizationUnitId = header.UnitId;
        CustomerId = header.Customer.Id;
        CustomerName = header.Customer.Name;
        CustomerCode = header.Customer.Code;
        DocumentDate = header.Date;
        YearId = header.YearId;
        Mode = header.Mode;
        BankAccountId = header.Account.Id;
        BankAccountName = header.Account.Name;
        BankAccountKind = header.Account.Kind;
        Reference = Cut(header.Reference, ReferenceMaxLength);
        ChequeNumber = header.Mode == AdvanceModes.Cheque ? Cut(header.ChequeNumber, ChequeMaxLength) : null;
        ChequeDate = header.Mode == AdvanceModes.Cheque ? header.ChequeDate : null;
        Amount = header.Amount;
        Note = Cut(header.Note, NoteMaxLength);
    }

    protected abstract void MarkAllocationsPosted();
}

/// <summary>An allocation of a receipt as checked by the save: the Engine's open debit item (invoice / opening), its open amount, the allocated amount and discount.</summary>
public sealed record ReceiptAllocationValues(Guid OpenItemId, string DocumentRef, DateOnly? DocumentDate, DateOnly? DueDate, decimal OpenAmount, decimal Amount, decimal Discount);

/// <summary>
/// A customer receipt (SalesReturnsAndReceipts.md §2): money from a named customer allocated to open invoices (with an optional settlement
/// discount); the unallocated rest stays on account (an Advance open item with the receipt number).
/// </summary>
public sealed class CustomerReceipt : CustomerMoneyDocument
{
    private readonly List<CustomerReceiptAllocation> allocations = [];

    private CustomerReceipt()
    {
    }

    public decimal Allocated { get; private set; }

    public decimal Discount { get; private set; }

    public decimal OnAccount { get; private set; }

    public IReadOnlyList<CustomerReceiptAllocation> Allocations => allocations;

    protected override string DraftPrefix => "RCPT-";

    protected override string AccountErrorCode => CustomerMoneyErrors.ReceiptAccountInvalid;

    protected override string CustomerErrorCode => CustomerMoneyErrors.ReceiptCustomerInvalid;

    public static CustomerReceipt Draft(Guid organizationId, CustomerMoneyHeader header, IReadOnlyList<ReceiptAllocationValues> values)
    {
        var receipt = new CustomerReceipt();
        receipt.Init(Guid.CreateVersion7(), organizationId);
        receipt.Apply(header, values);
        return receipt;
    }

    /// <summary>
    /// Replaces header and allocations of a draft (CR-R4): each open item once, allocated + discount above zero and within its open amount,
    /// Σ allocated within the amount; on account = amount − Σ allocated.
    /// </summary>
    public void Apply(CustomerMoneyHeader header, IReadOnlyList<ReceiptAllocationValues> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        ApplyHeader(header);
        if (values.Count > MaxAllocations || values.Select(v => v.OpenItemId).Distinct().Count() != values.Count)
        {
            throw new DomainException(CustomerMoneyErrors.ReceiptAllocationInvalid, $"A receipt allocates to at most {MaxAllocations} documents, each once.");
        }

        foreach (var v in values)
        {
            if (v.Amount < 0m || v.Discount < 0m || v.Amount + v.Discount <= 0m || !IsMoney(v.Amount) || !IsMoney(v.Discount) || v.Amount + v.Discount > v.OpenAmount)
            {
                throw new DomainException(CustomerMoneyErrors.ReceiptAllocationInvalid,
                    $"{v.DocumentRef}: allocate and discount add up to more than zero and at most the open {v.OpenAmount:0.00}.");
            }
        }

        var allocated = values.Sum(v => v.Amount);
        if (allocated > header.Amount)
        {
            throw new DomainException(CustomerMoneyErrors.ReceiptOverAllocated, $"The allocations ({allocated:0.00}) are more than the amount received ({header.Amount:0.00}).");
        }

        allocations.Clear();
        var no = 1;
        foreach (var v in values)
        {
            allocations.Add(CustomerReceiptAllocation.Create(Id, no++, v));
        }

        Allocated = allocated;
        Discount = values.Sum(v => v.Discount);
        OnAccount = header.Amount - allocated;
    }

    protected override void MarkAllocationsPosted()
    {
        foreach (var allocation in allocations)
        {
            allocation.MarkPosted();
        }
    }
}

/// <summary>An allocation of a customer receipt: frozen once the receipt is posted.</summary>
public sealed class CustomerReceiptAllocation
{
    private CustomerReceiptAllocation()
    {
    }

    public Guid Id { get; private set; }

    public Guid ReceiptId { get; private set; }

    public int LineNo { get; private set; }

    public Guid OpenItemId { get; private set; }

    public string DocumentRef { get; private set; } = string.Empty;

    public DateOnly? DocumentDate { get; private set; }

    public DateOnly? DueDate { get; private set; }

    public decimal OpenAmount { get; private set; }

    public decimal Amount { get; private set; }

    public decimal Discount { get; private set; }

    public bool IsPosted { get; private set; }

    /// <summary>What the allocation settles on the open item (allocated + discount).</summary>
    public decimal Settled => Amount + Discount;

    internal static CustomerReceiptAllocation Create(Guid receiptId, int lineNo, ReceiptAllocationValues v) => new()
    {
        Id = Guid.CreateVersion7(),
        ReceiptId = receiptId,
        LineNo = lineNo,
        OpenItemId = v.OpenItemId,
        DocumentRef = v.DocumentRef,
        DocumentDate = v.DocumentDate,
        DueDate = v.DueDate,
        OpenAmount = v.OpenAmount,
        Amount = v.Amount,
        Discount = v.Discount,
    };

    internal void MarkPosted() => IsPosted = true;
}

/// <summary>An allocation of a refund as checked by the save: the Engine's open credit item (advance / credit note), its open amount, the refund and the Sales advance behind an AR number.</summary>
public sealed record RefundAllocationValues(Guid OpenItemId, string DocumentRef, string Kind, DateOnly? DocumentDate, decimal OpenAmount, decimal Amount, Guid? AdvanceId);

/// <summary>
/// A customer refund (SalesReturnsAndReceipts.md §3): money paid back against open credit items of a named customer (advance receipts,
/// receipts on account, credit notes); a refunded order advance lowers the order's advance held at posting.
/// </summary>
public sealed class CustomerRefund : CustomerMoneyDocument
{
    public const string AdvanceKind = "Advance";
    public const string CreditNoteKind = "CreditNote";

    private readonly List<CustomerRefundAllocation> allocations = [];

    private CustomerRefund()
    {
    }

    public IReadOnlyList<CustomerRefundAllocation> Allocations => allocations;

    protected override string DraftPrefix => "RFND-";

    protected override string AccountErrorCode => CustomerMoneyErrors.RefundAccountInvalid;

    protected override string CustomerErrorCode => CustomerMoneyErrors.RefundCustomerInvalid;

    public static CustomerRefund Draft(Guid organizationId, CustomerMoneyHeader header, IReadOnlyList<RefundAllocationValues> values)
    {
        var refund = new CustomerRefund();
        refund.Init(Guid.CreateVersion7(), organizationId);
        refund.Apply(header, values);
        return refund;
    }

    /// <summary>Replaces header and allocations of a draft (RF-R1, RF-R2): reason required, each item once, refund within its open amount, Σ = amount.</summary>
    public void Apply(CustomerMoneyHeader header, IReadOnlyList<RefundAllocationValues> values)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(values);
        if (header.Note is null || header.Note.Trim().Length < 3)
        {
            throw new DomainException(CustomerMoneyErrors.RefundReasonRequired, "Enter the reason for the refund (3 to 500 characters).");
        }

        ApplyHeader(header);
        if (values.Count is 0 or > MaxAllocations || values.Select(v => v.OpenItemId).Distinct().Count() != values.Count)
        {
            throw new DomainException(CustomerMoneyErrors.RefundAllocationInvalid, $"A refund pays back 1 to {MaxAllocations} credit items, each once.");
        }

        foreach (var v in values)
        {
            if (v.Amount <= 0m || !IsMoney(v.Amount) || v.Amount > v.OpenAmount || v.Kind is not (AdvanceKind or CreditNoteKind))
            {
                throw new DomainException(CustomerMoneyErrors.RefundAllocationInvalid, $"{v.DocumentRef}: the refund is above zero and at most the open {v.OpenAmount:0.00}.");
            }
        }

        var total = values.Sum(v => v.Amount);
        if (total != header.Amount)
        {
            throw new DomainException(CustomerMoneyErrors.RefundAmountMismatch, $"The refunds per item ({total:0.00}) must add up to the amount ({header.Amount:0.00}).");
        }

        allocations.Clear();
        var no = 1;
        foreach (var v in values)
        {
            allocations.Add(CustomerRefundAllocation.Create(Id, no++, v));
        }
    }

    protected override void MarkAllocationsPosted()
    {
        foreach (var allocation in allocations)
        {
            allocation.MarkPosted();
        }
    }
}

/// <summary>An allocation of a customer refund: frozen once the refund is posted.</summary>
public sealed class CustomerRefundAllocation
{
    private CustomerRefundAllocation()
    {
    }

    public Guid Id { get; private set; }

    public Guid RefundId { get; private set; }

    public int LineNo { get; private set; }

    public Guid OpenItemId { get; private set; }

    public string DocumentRef { get; private set; } = string.Empty;

    public string Kind { get; private set; } = CustomerRefund.AdvanceKind;

    public DateOnly? DocumentDate { get; private set; }

    public decimal OpenAmount { get; private set; }

    public decimal Amount { get; private set; }

    /// <summary>The Sales advance receipt behind an <c>AR/…</c> item (its order's advance held goes down at posting); null otherwise.</summary>
    public Guid? AdvanceId { get; private set; }

    public bool IsPosted { get; private set; }

    internal static CustomerRefundAllocation Create(Guid refundId, int lineNo, RefundAllocationValues v) => new()
    {
        Id = Guid.CreateVersion7(),
        RefundId = refundId,
        LineNo = lineNo,
        OpenItemId = v.OpenItemId,
        DocumentRef = v.DocumentRef,
        Kind = v.Kind,
        DocumentDate = v.DocumentDate,
        OpenAmount = v.OpenAmount,
        Amount = v.Amount,
        AdvanceId = v.AdvanceId,
    };

    internal void MarkPosted() => IsPosted = true;
}
