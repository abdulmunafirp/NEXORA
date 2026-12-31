using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Domain.Bills;

namespace Nexora.Purchasing.Domain.Payments;

/// <summary>Payment modes (SupplierPayments.md §1.1, Z9); the mode is also the mapping dimension <c>paymentMethod</c>.</summary>
public static class PaymentModes
{
    public const string BankTransfer = "BankTransfer";
    public const string Cheque = "Cheque";
    public const string Cash = "Cash";
    public const string Upi = "Upi";

    public static IReadOnlyList<string> All { get; } = [BankTransfer, Cheque, Cash, Upi];
}

/// <summary>Kinds of the Engine's bank / cash accounts.</summary>
public static class BankAccountKinds
{
    public const string Bank = "Bank";
    public const string Cash = "Cash";
}

/// <summary>Error codes of supplier payments (SupplierPayments.md).</summary>
public static class PaymentErrors
{
    public const string ModeInvalid = "payment.mode_invalid";
    public const string ModeAccountMismatch = "payment.mode_account_mismatch";
    public const string BankAccountInvalid = "payment.bank_account_invalid";
    public const string InstrumentRequired = "payment.instrument_required";
    public const string InstrumentDateInvalid = "payment.instrument_date_invalid";
    public const string AmountInvalid = "payment.amount_invalid";
    public const string AllocationUnknown = "payment.allocation_unknown";
    public const string AllocationInvalid = "payment.allocation_invalid";
    public const string DiscountForbidden = "payment.discount_forbidden";
    public const string CashLimitExceeded = "payment.cash_limit_exceeded";
    public const string ExceedsOpen = "allocation.exceeds_open";
}

/// <summary>The header of a payment as saved (names from the Party service and the Engine at the save).</summary>
public sealed record PaymentHeader(
    Guid PartyId, string PartyName, string PartyCode, DateOnly PaymentDate, Guid YearId, string Mode, Guid BankAccountId, string BankAccountName, string BankAccountKind,
    string? InstrumentNo, DateOnly? InstrumentDate, decimal PaidAmount, string? Note);

/// <summary>An allocation line as computed by the save: the open item seen on the screen, its outstanding, the discount and the money allocated.</summary>
public sealed record PaymentAllocationValues(
    Guid OpenItemId, string DocumentRef, Guid? BillId, DateOnly DocumentDate, DateOnly DueDate, decimal Outstanding, decimal Discount, bool DiscountOverridden, decimal Amount);

/// <summary>
/// A supplier payment (SupplierPayments.md §1.1): a draft with allocations by document ref, submitted to Workflow, numbered and immutable
/// once posted (guard trigger); it later records the Accounting Engine's answer. <c>PaidAmount</c> is the money that leaves the bank; its
/// part that is not allocated is the advance (P2B-Q5).
/// </summary>
public sealed class SupplierPayment : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxAllocations = 200;
    public const int NoteMaxLength = 500;
    public const int InstrumentNoMaxLength = 50;

    private readonly List<SupplierPaymentAllocation> allocations = [];

    private SupplierPayment()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid PartyId { get; private set; }

    public string PartyName { get; private set; } = string.Empty;

    public string PartyCode { get; private set; } = string.Empty;

    public DateOnly PaymentDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = BillStatuses.Draft;

    public string Mode { get; private set; } = PaymentModes.BankTransfer;

    public Guid BankAccountId { get; private set; }

    public string BankAccountName { get; private set; } = string.Empty;

    public string BankAccountKind { get; private set; } = BankAccountKinds.Bank;

    public string? InstrumentNo { get; private set; }

    public DateOnly? InstrumentDate { get; private set; }

    public decimal PaidAmount { get; private set; }

    public decimal DiscountAmount { get; private set; }

    public decimal AllocatedAmount { get; private set; }

    public decimal AdvanceAmount { get; private set; }

    public string? Note { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? ApprovedBy { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public string? PostedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string? RejectionReason { get; private set; }

    public string AccountingStatus { get; private set; } = BillAccountingStatuses.NotRequired;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<SupplierPaymentAllocation> Allocations => allocations;

    public static SupplierPayment Draft(Guid organizationId, Guid unitId, PaymentHeader header, IReadOnlyList<PaymentAllocationValues> values)
    {
        var id = Guid.CreateVersion7();
        var payment = new SupplierPayment
        {
            Id = id,
            OrganizationId = organizationId,
            OrganizationUnitId = unitId,
            DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant(),
        };
        payment.Apply(unitId, header, values);
        return payment;
    }

    /// <summary>Replaces header and allocations of a draft; discount, allocated and advance totals follow.</summary>
    public void Apply(Guid unitId, PaymentHeader header, IReadOnlyList<PaymentAllocationValues> values)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(values);
        EnsureStatus(BillStatuses.Draft);
        if (!PaymentModes.All.Contains(header.Mode))
        {
            throw new DomainException(PaymentErrors.ModeInvalid, "The mode is BankTransfer, Cheque, Cash or Upi.");
        }

        if ((header.Mode == PaymentModes.Cash) != (header.BankAccountKind == BankAccountKinds.Cash))
        {
            throw new DomainException(PaymentErrors.ModeAccountMismatch, "Cash payments are made from a cash account; every other mode from a bank account.");
        }

        var instrumentNo = header.InstrumentNo?.Trim();
        if (instrumentNo?.Length > InstrumentNoMaxLength)
        {
            throw new DomainException(PaymentErrors.InstrumentRequired, $"The instrument no. has at most {InstrumentNoMaxLength} characters.");
        }

        if (header.Mode == PaymentModes.Cheque && (string.IsNullOrEmpty(instrumentNo) || header.InstrumentDate is null))
        {
            throw new DomainException(PaymentErrors.InstrumentRequired, "A cheque payment needs the cheque no. and date.");
        }

        if (header.PaidAmount < 0 || !BillMath.IsMoney(header.PaidAmount))
        {
            throw new DomainException(PaymentErrors.AmountInvalid, "The amount paid is zero or more with at most 2 decimals.");
        }

        if (values.Count > MaxAllocations)
        {
            throw new DomainException(PaymentErrors.AllocationInvalid, $"A payment settles at most {MaxAllocations} open items.");
        }

        var note = header.Note?.Trim();
        if (note?.Length > NoteMaxLength)
        {
            throw new DomainException(PaymentErrors.AmountInvalid, $"The note has at most {NoteMaxLength} characters.");
        }

        var lines = new List<SupplierPaymentAllocation>();
        var no = 1;
        foreach (var value in values)
        {
            lines.Add(SupplierPaymentAllocation.Create(Id, no++, value));
        }

        if (lines.GroupBy(l => l.DocumentRef, StringComparer.Ordinal).Any(g => g.Count() > 1))
        {
            throw new DomainException(PaymentErrors.AllocationInvalid, "Each open item appears once on a payment.");
        }

        var allocatedMoney = lines.Sum(l => l.Amount);
        if (allocatedMoney > header.PaidAmount)
        {
            throw new DomainException(PaymentErrors.AmountInvalid, $"The allocations ({allocatedMoney}) exceed the amount paid ({header.PaidAmount}).");
        }

        var discount = lines.Sum(l => l.DiscountAmount);
        if (header.PaidAmount + discount <= 0)
        {
            throw new DomainException(PaymentErrors.AmountInvalid, "Enter the amount paid or settle an open item.");
        }

        OrganizationUnitId = unitId;
        PartyId = header.PartyId;
        PartyName = header.PartyName;
        PartyCode = header.PartyCode;
        PaymentDate = header.PaymentDate;
        YearId = header.YearId;
        Mode = header.Mode;
        BankAccountId = header.BankAccountId;
        BankAccountName = header.BankAccountName;
        BankAccountKind = header.BankAccountKind;
        InstrumentNo = string.IsNullOrEmpty(instrumentNo) ? null : instrumentNo;
        InstrumentDate = header.InstrumentDate;
        PaidAmount = header.PaidAmount;
        Note = string.IsNullOrEmpty(note) ? null : note;
        allocations.Clear();
        allocations.AddRange(lines);
        DiscountAmount = discount;
        AllocatedAmount = allocatedMoney + discount;
        AdvanceAmount = PaidAmount - allocatedMoney;
    }

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(BillErrors.StatusInvalid, $"The payment is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    public void Cancel()
    {
        EnsureStatus(BillStatuses.Draft);
        Status = BillStatuses.Cancelled;
    }

    public void Submit(Guid submissionId)
    {
        EnsureStatus(BillStatuses.Draft);
        Status = BillStatuses.Submitted;
        ApprovalSubmissionId = submissionId;
    }

    public void Approve(string? by, DateTimeOffset at)
    {
        EnsureStatus(BillStatuses.Submitted);
        ApprovedBy = by;
        ApprovedAt = at;
    }

    public void Reject(string reason, string? by, DateTimeOffset at)
    {
        EnsureStatus(BillStatuses.Submitted);
        Status = BillStatuses.Rejected;
        RejectionReason = Cut(reason, PurchaseBill.TextMaxLength);
        ApprovedBy = by;
        ApprovedAt = at;
    }

    /// <summary>The outstanding amounts the posting re-check read (the Engine re-checks again inside its posting).</summary>
    public void RefreshOutstanding(IReadOnlyDictionary<string, decimal> outstanding)
    {
        ArgumentNullException.ThrowIfNull(outstanding);
        EnsureStatus(BillStatuses.Submitted);
        foreach (var line in allocations)
        {
            if (outstanding.TryGetValue(line.DocumentRef, out var open))
            {
                line.Refresh(open);
            }
        }
    }

    public void AssignNumber(string number)
    {
        EnsureStatus(BillStatuses.Submitted);
        Number = number;
    }

    public void Post(string by, DateTimeOffset at)
    {
        EnsureStatus(BillStatuses.Submitted);
        if (Number is null)
        {
            throw new DomainException(BillErrors.StatusInvalid, "The payment has no number yet.");
        }

        Status = BillStatuses.Posted;
        PostedBy = by;
        PostedAt = at;
        AccountingStatus = BillAccountingStatuses.Pending;
    }

    public void AccountingCompleted(Guid journalId, string journalNumber)
    {
        AccountingStatus = BillAccountingStatuses.Posted;
        JournalId = journalId;
        JournalNumber = journalNumber;
        AccountingMessage = null;
    }

    public void AccountingFailed(string reasonCode, string message)
    {
        if (AccountingStatus == BillAccountingStatuses.Posted)
        {
            return;
        }

        AccountingStatus = BillAccountingStatuses.Failed;
        AccountingMessage = Cut($"{reasonCode}: {message}", PurchaseBill.MessageMaxLength);
    }

    private static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];
}

/// <summary>An open item a payment settles (SupplierPayments.md §1.2): money <c>Amount</c> plus <c>DiscountAmount</c>, never above the outstanding.</summary>
public sealed class SupplierPaymentAllocation
{
    public const int DocumentRefMaxLength = 50;

    private SupplierPaymentAllocation()
    {
    }

    public Guid Id { get; private set; }

    public Guid PaymentId { get; private set; }

    public int LineNo { get; private set; }

    public Guid OpenItemId { get; private set; }

    public string DocumentRef { get; private set; } = string.Empty;

    public Guid? BillId { get; private set; }

    public DateOnly DocumentDate { get; private set; }

    public DateOnly DueDate { get; private set; }

    public decimal OutstandingAmount { get; private set; }

    public decimal DiscountAmount { get; private set; }

    public bool DiscountOverridden { get; private set; }

    public decimal Amount { get; private set; }

    /// <summary>Money + discount settled on the open item.</summary>
    public decimal Settled => Amount + DiscountAmount;

    internal static SupplierPaymentAllocation Create(Guid paymentId, int lineNo, PaymentAllocationValues v)
    {
        var reference = v.DocumentRef?.Trim() ?? string.Empty;
        if (reference.Length is 0 or > DocumentRefMaxLength)
        {
            throw new DomainException(PaymentErrors.AllocationInvalid, $"Allocation {lineNo}: the document reference has 1 to {DocumentRefMaxLength} characters.");
        }

        if (v.Amount < 0 || v.Discount < 0 || !BillMath.IsMoney(v.Amount) || !BillMath.IsMoney(v.Discount) || v.Amount + v.Discount <= 0)
        {
            throw new DomainException(PaymentErrors.AllocationInvalid, $"Allocation {lineNo} ({reference}): amount and discount are zero or more with 2 decimals, together above zero.");
        }

        if (v.Amount + v.Discount > v.Outstanding)
        {
            throw new DomainException(PaymentErrors.ExceedsOpen, $"Allocation {lineNo} ({reference}): {v.Amount + v.Discount} exceeds the outstanding {v.Outstanding}.");
        }

        return new SupplierPaymentAllocation
        {
            Id = Guid.CreateVersion7(),
            PaymentId = paymentId,
            LineNo = lineNo,
            OpenItemId = v.OpenItemId,
            DocumentRef = reference,
            BillId = v.BillId,
            DocumentDate = v.DocumentDate,
            DueDate = v.DueDate,
            OutstandingAmount = v.Outstanding,
            DiscountAmount = v.Discount,
            DiscountOverridden = v.DiscountOverridden,
            Amount = v.Amount,
        };
    }

    internal void Refresh(decimal outstanding) => OutstandingAmount = outstanding;
}
